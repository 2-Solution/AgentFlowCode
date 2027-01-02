namespace AgentFlowCode.Web.Services;

using AgentFlowCode.Api.Contracts;

/// <summary>What waits for a person, shared by the header and the page in one window (issue #122): the header asks, both show the same.</summary>
public sealed class NeedsYou(ApiClient api)
{
    public event Action? Changed;

    /// <summary>Null until the server answered once; then the last answer stays.</summary>
    public NeedsYouDto? Now { get; private set; }

    public int Count => this.Now is { } now ? now.Runs.Count + now.Broken.Count : 0;

    public async Task ReadAsync(CancellationToken cancellationToken = default)
    {
        this.Now = await api.GetNeedsYouAsync(cancellationToken) ?? this.Now;
        this.Changed?.Invoke();
    }
}
