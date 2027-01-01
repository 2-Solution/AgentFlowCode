namespace AgentFlowCode.Api.Assistant;

using System.ClientModel;
using System.ClientModel.Primitives;
using System.Text.Json;
using System.Text.Json.Nodes;
using AgentFlowCode.Application.Execution;
using AgentFlowCode.Domain;
using Microsoft.Extensions.AI;
using OpenAI;

/// <summary>Connects the conversation with an inference server.</summary>
public interface IAssistantModel
{
    /// <exception cref="InvalidOperationException">The system cannot be used; the text says why.</exception>
    IChatClient Connect(InferenceSystem system);
}

public sealed class AssistantModel(IInferenceClientFactory clients) : IAssistantModel
{
    public IChatClient Connect(InferenceSystem system)
    {
        var key = system.ApiKeyEnvVar is null ? null : Environment.GetEnvironmentVariable(system.ApiKeyEnvVar);
        if (system.ApiKeyEnvVar is not null && string.IsNullOrEmpty(key))
        {
            throw new InvalidOperationException($"The key for '{system.Name}' is missing: the variable {system.ApiKeyEnvVar} is not set on the server.");
        }

        var options = new OpenAIClientOptions
        {
            Endpoint = new Uri(system.BaseUrl),
            Transport = new HttpClientPipelineTransport(clients.Create(system)),
            NetworkTimeout = ConversationService.LongestTurn,
        };

        // Servers of one's own often need no key, but the library wants one.
        return new OpenAIClient(new ApiKeyCredential(key ?? "none"), options).GetChatClient(system.DefaultModel).AsIChatClient();
    }
}

/// <summary>A tool as the model sees it.</summary>
internal sealed class ToolFunction(string name, string description, JsonElement schema, Func<JsonObject, CancellationToken, Task<string>> run) : AIFunction
{
    public override string Name => name;

    public override string Description => description;

    public override JsonElement JsonSchema => schema;

    protected override async ValueTask<object?> InvokeCoreAsync(AIFunctionArguments arguments, CancellationToken cancellationToken) =>
        await run(new JsonObject(arguments.Where(a => a.Value is not null).Select(a => KeyValuePair.Create(a.Key, JsonSerializer.SerializeToNode(a.Value)))), cancellationToken);
}
