namespace AgentFlowCode.IntegrationTests;

using System.Runtime.CompilerServices;
using AgentFlowCode.Api.Assistant;
using AgentFlowCode.Domain;
using Microsoft.Extensions.AI;
using Shouldly;

/// <summary>A model that answers what the test says, and keeps what it was sent.</summary>
internal sealed class ScriptedModel : IAssistantModel, IChatClient
{
    public Queue<Func<List<ChatMessage>, ChatResponse>> Steps { get; } = new();

    public List<List<ChatMessage>> Seen { get; } = [];

    /// <summary>An assertion inside a step; the service would take it for a failing model.</summary>
    public ShouldAssertException? Failure { get; private set; }

    public IChatClient Connect(InferenceSystem system) => this;

    public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        List<ChatMessage> all = [.. messages];
        this.Seen.Add(all);
        try
        {
            return Task.FromResult(this.Steps.Dequeue()(all));
        }
        catch (ShouldAssertException e)
        {
            this.Failure = e;
            throw;
        }
    }

    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        await Task.CompletedTask;
        yield break;
    }

    public object? GetService(Type serviceType, object? serviceKey = null) => null;

    public void Dispose()
    {
    }
}
