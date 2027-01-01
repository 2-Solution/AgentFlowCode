namespace AgentFlowCode.Web.Services;

using System.Net;
using AgentFlowCode.Api.Contracts;

public enum NodeKind
{
    Browser,
    Model,
    Stage,
    AgentProvider,
    CodeHost,
}

public enum NodeState
{
    /// <summary>Nobody asked it.</summary>
    Unknown,
    Good,
    Bad,
}

/// <param name="From">The service that opens the connection: web, api, agents or stages.</param>
/// <param name="Link">Protocol and port of that connection.</param>
/// <param name="Uses">What works with it, each with a page to go to.</param>
public sealed record NetNode(
    string Key, string Name, NodeKind Kind, bool InNetwork, NodeState State, string StateText, string Address, string From, string Link,
    IReadOnlyList<(string Text, string Href)> Uses, IReadOnlyList<(string Name, string Value)> Facts, string? Problem = null, (string Text, string Href)? Manage = null);

public sealed record ProjectSetup(ProjectDetailDto Project, IReadOnlyList<StageDto> Stages);

/// <summary>
/// Reads the topology from what is set up already (ADR 0051, 0053): nothing is
/// entered twice and nothing is shown that is not there.
/// </summary>
public static class Surroundings
{
    public static IReadOnlyList<NetNode> Of(
        IReadOnlyList<InferenceSystemDto> systems, IReadOnlyList<AgentSignInDto> agents, IReadOnlyList<ProjectSetup> projects,
        IReadOnlyDictionary<Guid, string> repositoryStates, IReadOnlyDictionary<Guid, StageStateDto?> stageStates, IReadOnlyDictionary<Guid, InferenceStateDto?> modelStates)
    {
        var nodes = new List<NetNode>();
        foreach (var host in systems.GroupBy(s => Authority(s.BaseUrl) ?? s.Name, StringComparer.OrdinalIgnoreCase))
        {
            var states = host.Select(s => modelStates.GetValueOrDefault(s.Id)).OfType<InferenceStateDto>().ToList();
            var bad = states.FirstOrDefault(s => !s.IsReachable || s.Problem is not null);
            var name = HostOf(host.First().BaseUrl) ?? host.Key;
            nodes.Add(new NetNode(
                "model:" + host.Key, string.Join(", ", host.Select(s => s.Name)), NodeKind.Model, IsInNetwork(name),
                bad is not null ? NodeState.Bad : states.Count > 0 ? NodeState.Good : NodeState.Unknown,
                bad is { IsReachable: false } ? "down" : bad is not null ? "error" : states.Count > 0 ? $"{states.Max(s => s.Milliseconds)} ms" : "not checked",
                host.Key, "api", LinkOf(host.First().BaseUrl),
                host.Any(s => s.IsDefault) ? [("Default for steps without an endpoint, and for the conversation", "workflows")] : [],
                [.. host.SelectMany(s => new[] { ("Base URL", s.BaseUrl), ("Default model", s.DefaultModel), ("Key variable", s.ApiKeyEnvVar ?? "none") }).Distinct(),
                    .. states.Count > 0 ? new[] { ("Models served", states.Sum(s => s.Models.Count).ToString(System.Globalization.CultureInfo.InvariantCulture)) } : []],
                bad?.Problem, ("Configure", "ai")));
        }

        foreach (var stages in projects.SelectMany(p => p.Stages.Select(s => (p.Project, Stage: s))).GroupBy(x => StageHost(x.Stage), StringComparer.OrdinalIgnoreCase))
        {
            var states = stages.Select(x => stageStates.GetValueOrDefault(x.Stage.Id)).ToList();
            var failed = states.FirstOrDefault(s => s?.IsHealthy == false);
            var first = stages.First().Stage;
            nodes.Add(new NetNode(
                "stage:" + stages.Key, stages.Key, NodeKind.Stage, IsInNetwork(stages.Key),
                failed is not null ? NodeState.Bad : states.Any(s => s?.IsHealthy == true) ? NodeState.Good : NodeState.Unknown,
                failed is not null ? "unhealthy" : states.Any(s => s?.IsHealthy == true) ? "healthy" : "not checked",
                first.Target ?? first.Address ?? first.Name, first.ReachedBy is "Ssh" or "Docker" or "Kubernetes" ? "stages" : "api", StageLink(first),
                [.. stages.Select(x => ($"{x.Project.Name} / {x.Stage.Name}", $"projects/{x.Project.Id}"))],
                [.. stages.SelectMany(x => new[]
                {
                    (x.Stage.Name, $"{x.Stage.Kind}, by {x.Stage.ReachedBy}"), ("Target", x.Stage.Target), ("URL", x.Stage.Address), ("Health check", x.Stage.HealthAddress),
                    ("Version", stageStates.GetValueOrDefault(x.Stage.Id)?.Version),
                }.Where(f => !string.IsNullOrEmpty(f.Item2)).Select(f => (f.Item1, f.Item2!))).Distinct()],
                failed?.Details));
        }

        foreach (var agent in agents.Where(a => a is { Problem: null, SignedInBy: not null and not "own server" }))
        {
            var host = ProviderHost(agent);
            nodes.Add(new NetNode(
                "agent:" + agent.Harness, AgentName(agent.Harness), NodeKind.AgentProvider, false, NodeState.Good, "ready",
                host, "agents", "https via proxy", [], [("Auth", agent.SignedInBy!), ("Host", host), ("Egress", "agent-proxy, allow list")], null, ("Configure", "ai")));
        }

        foreach (var host in projects.SelectMany(p => p.Project.Repositories.Where(r => r.SourceType != "LocalGit").Select(r => (p.Project, Repository: r)))
            .GroupBy(x => HostOf(x.Repository.Location) ?? CodeHost(x.Repository.SourceType), StringComparer.OrdinalIgnoreCase))
        {
            var states = host.Select(x => repositoryStates.GetValueOrDefault(x.Repository.Id)).ToList();
            var bad = states.FirstOrDefault(s => s is "misconfigured" or "unreachable" || s?.StartsWith("http_", StringComparison.Ordinal) == true);
            nodes.Add(new NetNode(
                "code:" + host.Key, CodeHost(host.First().Repository.SourceType), NodeKind.CodeHost, IsInNetwork(host.Key),
                bad is not null ? NodeState.Bad : states.Contains("connected") ? NodeState.Good : NodeState.Unknown,
                bad ?? (states.Contains("connected") ? "connected" : "not checked"), host.Key, "api", LinkOf(host.First().Repository.Location),
                [.. host.Select(x => ($"{x.Project.Name} / {x.Repository.Name}", $"projects/{x.Project.Id}"))],
                [.. host.Select(x => (x.Repository.Name, x.Repository.Location))]));
        }

        return nodes;
    }

    /// <summary>The device this page is open on, from what its browser says about itself.</summary>
    public static NetNode Viewer(string userAgent, string address)
    {
        string Find(params (string Mark, string Name)[] marks) => marks.FirstOrDefault(m => userAgent.Contains(m.Mark, StringComparison.OrdinalIgnoreCase)).Name ?? "unknown";
        var system = Find(("Android", "Android"), ("iPhone", "iOS"), ("iPad", "iPadOS"), ("Windows", "Windows"), ("Mac OS", "macOS"), ("Linux", "Linux"));
        var browser = Find(("Edg", "Edge"), ("Firefox", "Firefox"), ("Chrome", "Chrome"), ("Safari", "Safari"));
        return new NetNode("viewer", "You", NodeKind.Browser, true, NodeState.Good, "online", $"{browser} / {system}", "web", LinkOf(address), [],
            [("Browser", browser), ("System", system), ("Connected to", address)]);
    }

    public static string AgentName(string harness) => RunView.RunCardMapper.HarnessName(harness);

    /// <summary>Where the code of a task goes when this agent works on it.</summary>
    public static string ProviderHost(AgentSignInDto agent) => (agent.Harness, agent.SignedInBy) switch
    {
        ("claude", _) => "api.anthropic.com",
        ("codex", "API key") => "api.openai.com",
        ("codex", _) => "chatgpt.com",
        ("copilot", _) => "api.githubcopilot.com",
        ("gemini", "API key") => "generativelanguage.googleapis.com",
        ("gemini", _) => "cloudcode-pa.googleapis.com",
        (_, "own server") => "your model server",
        _ => "provider of its model",
    };

    public static string? HostOf(string address) =>
        Uri.TryCreate(address, UriKind.Absolute, out var uri) && uri.Host.Length > 0 ? uri.Host : null;

    public static string? Authority(string address) =>
        Uri.TryCreate(address, UriKind.Absolute, out var uri) && uri.Host.Length > 0 ? $"{uri.Host}:{uri.Port}" : null;

    public static bool IsInNetwork(string host)
    {
        if (IPAddress.TryParse(host.Trim('[', ']'), out var ip))
        {
            var bytes = ip.MapToIPv6().GetAddressBytes()[12..];
            return IPAddress.IsLoopback(ip) || ip.IsIPv6LinkLocal || ip.IsIPv6UniqueLocal
                || (ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork
                    && (bytes[0] == 10 || (bytes[0] == 172 && bytes[1] is >= 16 and < 32) || (bytes[0] == 192 && bytes[1] == 168)));
        }

        return !host.Contains('.') || new[] { ".local", ".lan", ".home", ".internal", ".fritz.box" }.Any(e => host.EndsWith(e, StringComparison.OrdinalIgnoreCase));
    }

    private static string LinkOf(string address) =>
        Uri.TryCreate(address, UriKind.Absolute, out var uri) && uri.Host.Length > 0 ? $"{uri.Scheme} :{uri.Port}" : "https :443";

    private static string StageLink(StageDto stage) => stage.ReachedBy switch
    {
        "Ssh" => "ssh",
        "Docker" => stage.Target is { } target && Uri.TryCreate(target, UriKind.Absolute, out var uri) ? $"docker ({uri.Scheme})" : "docker",
        "Kubernetes" => "kubernetes api",
        "Pipeline" => "pipeline",
        _ => stage.Address is null ? "https" : LinkOf(stage.Address),
    };

    private static string StageHost(StageDto stage)
    {
        var target = stage.ReachedBy switch
        {
            "Ssh" => stage.Target?.Split('@')[^1],
            "Docker" when stage.Target is not null => HostOf(stage.Target),
            "Kubernetes" => stage.Target?.Split('/')[0],
            _ => null,
        };
        return target ?? (stage.Address is null ? null : HostOf(stage.Address)) ?? stage.Name;
    }

    private static string CodeHost(string sourceType) => sourceType switch
    {
        "AzureDevOps" => "Azure DevOps",
        "Github" => "GitHub",
        "Gitlab" => "GitLab",
        _ => sourceType,
    };
}
