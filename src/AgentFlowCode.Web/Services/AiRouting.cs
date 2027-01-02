namespace AgentFlowCode.Web.Services;

using AgentFlowCode.Api.Contracts;
using AgentFlowCode.Application.Execution;
using AgentFlowCode.Application.WorkflowModeling;

/// <param name="Place">Where its data goes: a host, "Your network", or null when nothing is sent.</param>
/// <param name="IsLocal">What it reads stays in the network.</param>
public sealed record Executor(
    string Key, string Name, string Sub, bool IsAgent, NodeState State, string StateText, string? Place, bool IsLocal,
    AgentSignInDto? Agent = null, InferenceSystemDto? Model = null, InferenceStateDto? Live = null);

/// <summary>Steps of one source that go to one executor.</summary>
public sealed record WorkFlow(string Source, string? Href, string Executor, IReadOnlyList<string> Steps);

/// <summary>What the page around the picture works with.</summary>
public sealed record AiFound(
    IReadOnlyList<Executor> Executors, IReadOnlyList<WorkFlow> Flows, IReadOnlyList<AgentSignInDto> Agents,
    IReadOnlyList<InferenceSystemDto> Models, IReadOnlyDictionary<Guid, InferenceStateDto?> States)
{
    public static AiFound Nothing { get; } = new([], [], [], [], new Dictionary<Guid, InferenceStateDto?>());
}

/// <summary>Which work goes to which agent or model (ADR 0053). Read from the workflows, stored nowhere.</summary>
public static class AiRouting
{
    public static string Conversation => L.T("Assistant");
    public static string Home => L.T("Your network");
    private const string Stub = "stub";

    public static (IReadOnlyList<Executor> Executors, IReadOnlyList<WorkFlow> Flows) Of(
        IReadOnlyList<AgentSignInDto> agents, IReadOnlyList<InferenceSystemDto> models, IReadOnlyDictionary<Guid, InferenceStateDto?> states,
        IReadOnlyList<(Guid Id, string Title, WorkflowSpec Spec)> workflows)
    {
        var fallback = models.FirstOrDefault(m => m.IsDefault)?.Name;
        var flows = new List<WorkFlow>();
        if (fallback is not null)
        {
            flows.Add(new WorkFlow(Conversation, null, "model:" + fallback, [L.T("Answers and suggestions")]));
        }

        foreach (var (id, title, spec) in workflows)
        {
            flows.AddRange(spec.Nodes.SelectMany(n => (n.Branches ?? []).SelectMany(b => b).Prepend(n)).Where(IsWork)
                .GroupBy(n => KeyOf(n, spec.InferenceDefault ?? fallback), n => n.Title)
                .Select(g => new WorkFlow(title, $"workflows/{id}", g.Key, [.. g])));
        }

        List<Executor> executors = [.. models.Select(m => Of(m, states.GetValueOrDefault(m.Id))), // What nobody set up and nobody uses is offered under "Add", not shown here.
            .. agents.Where(a => a.IsSetUp || flows.Any(f => f.Executor == "agent:" + a.Harness)).Select(Of)];
        if (flows.Any(f => f.Executor == Stub))
        {
            executors.Add(new Executor(Stub, "Stub", L.T("no model, fixed answers"), false, NodeState.Unknown, L.T("for trials"), null, true));
        }

        // A workflow may name something nobody set up: that is worth seeing.
        executors.AddRange(flows.Select(f => f.Executor).Distinct().Where(k => executors.All(e => e.Key != k)).ToList()
            .Select(k => new Executor(k, k[(k.IndexOf(':', StringComparison.Ordinal) + 1)..], L.T("not configured"), false, NodeState.Bad, "missing", null, true)));
        return ([.. executors.OrderBy(e => e.Key == Stub).ThenByDescending(e => flows.Where(f => f.Executor == e.Key).Sum(f => f.Steps.Count)).ThenBy(e => e.State != NodeState.Good)], flows);
    }

    private static Executor Of(InferenceSystemDto model, InferenceStateDto? live)
    {
        var host = Surroundings.HostOf(model.BaseUrl) ?? model.BaseUrl;
        var isLocal = Surroundings.IsInNetwork(host);
        return new Executor("model:" + model.Name, model.Name, model.DefaultModel, false,
            live is null ? NodeState.Unknown : live.Problem is null && !IsMissing(model, live) ? NodeState.Good : NodeState.Bad,
            live is null ? L.T("not checked") : !live.IsReachable ? L.T("down") : live.Problem is not null ? L.T("error") : IsMissing(model, live) ? L.T("model missing") : L.T("{0} ms", live.Milliseconds),
            isLocal ? Home : host, isLocal, null, model, live);
    }

    private static Executor Of(AgentSignInDto agent)
    {
        var host = agent.EndpointUrl is { } url ? Surroundings.HostOf(url) ?? url : Surroundings.ProviderHost(agent);
        var isLocal = agent.EndpointUrl is null ? agent.SignedInBy == "own server" : Surroundings.IsInNetwork(host);
        return new Executor("agent:" + agent.Harness, Surroundings.AgentName(agent.Harness), agent.Model ?? (agent.SignedInBy == "subscription" ? L.T("account") : agent.SignedInBy) ?? L.T("no model access"), true,
            agent.Problem is not null ? NodeState.Bad : agent.SignedInBy is not null ? NodeState.Good : NodeState.Unknown,
            agent.Problem is not null ? L.T("off") : agent.SignedInBy is not null ? L.T("ready") : L.T("no access"), isLocal ? Home : host, isLocal, agent);
    }

    /// <summary>The endpoint answers, but does not know the model it should use.</summary>
    public static bool IsMissing(InferenceSystemDto model, InferenceStateDto live) => live.Models.Count > 0 && !live.Models.Contains(model.DefaultModel);

    private static bool IsWork(WorkflowNodeSpec node) =>
        node is { System: null, IsDecision: false, Branches: null } && node.Role is not ("approval" or "consolidate" or "terminal");

    private static string KeyOf(WorkflowNodeSpec node, string? endpoint) =>
        CodingHarness.IsKnown(node.Harness) ? "agent:" + node.Harness.ToLowerInvariant()
        : node.Harness == "inference" ? "model:" + (node.Inference ?? endpoint ?? L.T("default inference server")) : Stub;
}
