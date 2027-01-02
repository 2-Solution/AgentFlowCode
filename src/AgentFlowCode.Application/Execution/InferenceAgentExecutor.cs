namespace AgentFlowCode.Application.Execution;

using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using AgentFlowCode.Domain;
using Microsoft.Agents.AI.Workflows;

/// <summary>
/// Agent node executed on a registered inference server: sends the node's
/// role prompt plus the incoming message to the OpenAI-compatible
/// chat-completions endpoint and returns the answer as the node output.
/// The API key is read from the environment variable NAMED by the inference
/// system at execution time — no secret is ever stored or logged (ADR 0012).
/// </summary>
internal sealed class InferenceAgentExecutor : Executor<FlowMessage, FlowMessage>
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
    };

    private readonly InferenceSystem system;
    private readonly HttpClient httpClient;
    private readonly string role;
    private readonly bool proposesChoices;
    private readonly bool reviews;
    private readonly RunDossier? dossier;
    private readonly string? instructions;

    /// <param name="id">Executor id, equal to the workflow node id.</param>
    /// <param name="role">Agent role (architect, implementer, ...).</param>
    /// <param name="harness">Agent harness identifier (e.g. openai-compatible).</param>
    /// <param name="system">The bound inference server (registry entry).</param>
    public InferenceAgentExecutor(string id, string role, string harness, InferenceSystem system)
        : this(id, role, harness, system, new HttpClient())
    {
    }

    /// <param name="proposesChoices">True when the node's question takes the agent's own options (ADR 0029).</param>
    /// <param name="httpClient">Client for the system's endpoint (from <see cref="IInferenceClientFactory"/>).</param>
    public InferenceAgentExecutor(
        string id, string role, string harness, InferenceSystem system, HttpClient httpClient,
        bool proposesChoices = false, bool reviews = false, RunDossier? dossier = null, string? instructions = null)
        : base(id)
    {
        this.system = system;
        this.httpClient = httpClient;
        this.role = role;
        this.proposesChoices = proposesChoices;
        this.reviews = reviews;
        this.dossier = dossier;
        this.instructions = instructions;
    }

    public override async ValueTask<FlowMessage> HandleAsync(
        FlowMessage message, IWorkflowContext context, CancellationToken cancellationToken = default)
    {
        var system = this.SystemPrompt(message.MayAsk);
        var user = this.dossier?.BriefFor(this.Id, message) ?? message.Content;
        var content = this.dossier is null
            ? await AskAsync(this.system, this.httpClient, this.Id, system, user, cancellationToken)
            : await this.dossier.RunStepAsync(this.Id, $"{system}\n\n{user}", () => AskAsync(this.system, this.httpClient, this.Id, system, user, cancellationToken));
        return await AgentAnswer.ReadAsync(this.Id, content, message, this.proposesChoices, this.reviews, this.role, this.dossier, cancellationToken);
    }

    internal static async Task<string> AskAsync(InferenceSystem server, HttpClient client, string nodeId, string system, string user, CancellationToken cancellationToken)
    {
        var apiKey = server.ApiKeyEnvVar is null
            ? null
            : Environment.GetEnvironmentVariable(server.ApiKeyEnvVar);

        if (server.ApiKeyEnvVar is not null && string.IsNullOrEmpty(apiKey))
        {
            throw new InvalidOperationException(
                $"Environment variable '{server.ApiKeyEnvVar}' (API key of inference server '{server.Name}') is not set; cannot execute node '{nodeId}'.");
        }

        // HttpClient treats the base URL's last segment as the "file"; join
        // with an explicit slash so a base like http://host/v1 keeps its path.
        var endpoint = new Uri(new Uri(server.BaseUrl.TrimEnd('/') + "/"), "chat/completions");

        using var request = new HttpRequestMessage(HttpMethod.Post, endpoint)
        {
            Content = new StringContent(JsonSerializer.Serialize(new
            {
                model = server.DefaultModel,
                messages = new object[]
                {
                    new { role = "system", content = system },
                    new { role = "user", content = user },
                },
            }), Encoding.UTF8, "application/json"),
        };

        if (!string.IsNullOrEmpty(apiKey))
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
        }

        using var response = await SendAsync(server, client, nodeId, request, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException(
                $"Inference server '{server.Name}' answered HTTP {(int)response.StatusCode} for node '{nodeId}'.");
        }

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        var completion = await JsonSerializer.DeserializeAsync<ChatCompletionDto>(stream, JsonOptions, cancellationToken)
            ?? throw new InvalidOperationException($"Inference server '{server.Name}' returned an empty completion for node '{nodeId}'.");

        return completion.Choices?.FirstOrDefault()?.Message?.Content
            ?? throw new InvalidOperationException($"Inference server '{server.Name}' returned no message content for node '{nodeId}'.");
    }

    private static async Task<HttpResponseMessage> SendAsync(InferenceSystem server, HttpClient client, string nodeId, HttpRequestMessage request, CancellationToken cancellationToken)
    {
        try
        {
            return await client.SendAsync(request, cancellationToken);
        }
        catch (TaskCanceledException e) when (!cancellationToken.IsCancellationRequested)
        {
            throw new InvalidOperationException(
                $"Inference server '{server.Name}' did not answer within {client.Timeout.TotalMinutes:0.#} minutes for node '{nodeId}'.", e);
        }
    }

    private string SystemPrompt(bool mayAsk) => RoleInstructions.For(this.role, !this.proposesChoices && this.dossier?.HasPlan == true, this.instructions, this.dossier?.SplitsWork == true)
        + "\n\nYou have no tools: you cannot read files or run commands, so never say you did."
        + "\n\n" + Handoff.Instruction
        + (this.proposesChoices && mayAsk ? "\n\n" + AgentQuestionProposal.Instruction : string.Empty)
        + (this.reviews ? "\n\n" + ReviewVerdict.Instruction : string.Empty);

    private sealed class ChatCompletionDto
    {
        public List<ChoiceDto>? Choices { get; set; }
    }

    private sealed class ChoiceDto
    {
        public MessageDto? Message { get; set; }
    }

    private sealed class MessageDto
    {
        public string? Content { get; set; }
    }
}
