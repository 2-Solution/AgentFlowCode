namespace AgentFlowCode.Application.WorkflowDerivation;

using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using AgentFlowCode.Application.Execution;
using AgentFlowCode.Application.Inference;
using AgentFlowCode.Application.WorkflowModeling;
using AgentFlowCode.Domain;

/// <summary>
/// LLM refinement of the heuristic draft over the configured default
/// inference server (ADR 0011, ADR 0020). When no inference server is
/// configured it returns null immediately — no HTTP call, no crash; the
/// heuristic draft stands alone. Any failure of the call or of the answer
/// (unparseable YAML, wrong kind) also degrades to null. The prompt and
/// the answer are never logged.
/// </summary>
public sealed class InferenceWorkflowRefiner(
    IInferenceSystemRegistry registry,
    IInferenceClientFactory clientFactory) : IWorkflowRefiner
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
    };

    public async Task<WorkflowRefinement?> RefineAsync(
        WorkflowSpec draft,
        IReadOnlyList<WorkflowDerivationReportEntry> report,
        CancellationToken cancellationToken = default)
    {
        var system = await registry.GetDefaultAsync(cancellationToken);
        if (system is null)
        {
            return null;
        }

        var signals = string.Join(
            "\n",
            report.Select(entry => $"- {entry.File} ({entry.Signal}, {entry.Strength})"));

        var yaml = WorkflowYamlWriter.Write(draft);
        var prompt = new StringBuilder()
            .AppendLine("The following workflow draft was derived deterministically from a repository:")
            .AppendLine(yaml)
            .AppendLine()
            .AppendLine("Repository signals that fed it:")
            .AppendLine(signals)
            .AppendLine()
            .AppendLine("Improve titles and descriptions, order the actions sensibly and keep every agent node")
            .AppendLine("with harness 'stub'. Answer with the complete workflow YAML only, no commentary.")
            .ToString();

        try
        {
            var client = clientFactory.Create(system);
            var endpoint = new Uri(new Uri(system.BaseUrl.TrimEnd('/') + "/"), "chat/completions");

            using var request = new HttpRequestMessage(HttpMethod.Post, endpoint)
            {
                Content = new StringContent(JsonSerializer.Serialize(new
                {
                    model = system.DefaultModel,

                    // Reasoning models spend their completion budget on
                    // reasoning tokens before emitting the answer: without a
                    // generous max_tokens the YAML content arrives empty
                    // (finish_reason=length) and the refinement degrades to
                    // the heuristic draft. Observed with a vLLM-served
                    // reasoning model on 2027-01-01.
                    max_tokens = 4096,
                    messages = new object[]
                    {
                        new { role = "system", content = "You refine deterministic agent workflow drafts. You answer with YAML only." },
                        new { role = "user", content = prompt },
                    },
                }), Encoding.UTF8, "application/json"),
            };

            // Same key handling as InferenceAgentExecutor (ADR 0012): the
            // key lives in the environment variable NAMED by the system
            // row, never stored anywhere else.
            if (system.ApiKeyEnvVar is { } apiKeyEnvVar)
            {
                var apiKey = Environment.GetEnvironmentVariable(apiKeyEnvVar);
                if (string.IsNullOrEmpty(apiKey))
                {
                    return null;
                }

                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
            }

            using var response = await client.SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                return null;
            }

            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            var completion = await JsonSerializer.DeserializeAsync<ChatCompletionDto>(stream, JsonOptions, cancellationToken);
            var content = completion?.Choices?.FirstOrDefault()?.Message?.Content;
            if (string.IsNullOrWhiteSpace(content))
            {
                return null;
            }

            var model = new WorkflowYamlParser().Parse(StripFences(content));
            var spec = WorkflowYamlWriter.ToSpec(model);
            return new WorkflowRefinement(
                spec, $"Refined via inference server '{system.Name}'; the heuristic draft was adjusted.");
        }
        catch (Exception)
        {
            // Graceful degradation: a failed or invalid refinement keeps the
            // heuristic draft (ADR 0020).
            return null;
        }
    }

    /// <summary>Strips markdown code fences the model may have added around the YAML.</summary>
    private static string StripFences(string content)
    {
        var text = content.Trim();
        if (!text.StartsWith("```", StringComparison.Ordinal))
        {
            return text;
        }

        var firstNewline = text.IndexOf('\n');
        if (firstNewline < 0)
        {
            return text;
        }

        text = text[(firstNewline + 1)..];
        var closing = text.LastIndexOf("```", StringComparison.Ordinal);
        return closing >= 0 ? text[..closing].TrimEnd() : text;
    }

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
