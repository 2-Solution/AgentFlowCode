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
    Tracker,

    /// <summary>A server with tools for agents.</summary>
    ToolServer,

    /// <summary>Where people are told something (ADR 0074).</summary>
    Channel,

    /// <summary>A thing somebody wrote down (ADR 0070).</summary>
    Device,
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
    IReadOnlyList<(string Text, string Href)> Uses, IReadOnlyList<(string Name, string Value)> Facts, string? Problem = null, (string Text, string Href)? Manage = null)
{
    /// <summary>The projects that may use it; null when all may.</summary>
    public IReadOnlyList<PersonDto>? Projects { get; init; }

    public string Scope => Projects is null ? L.T("All projects") : Projects.Count == 0 ? L.T("No project") : string.Join(", ", Projects.Select(p => p.Name));
}

public sealed record ProjectSetup(ProjectDetailDto Project, IReadOnlyList<StageDto> Stages);

/// <summary>
/// Reads the topology from what is set up already (ADR 0051, 0053): nothing is
/// entered twice and nothing is shown that is not there.
/// </summary>
public static class Surroundings
{
    public static IReadOnlyList<NetNode> Of(
        IReadOnlyList<InferenceSystemDto> systems, IReadOnlyList<AgentSignInDto> agents, IReadOnlyList<ProjectSetup> projects,
        IReadOnlyList<ConnectionDto> connections,
        IReadOnlyDictionary<Guid, StageStateDto?> connectionStates, IReadOnlyDictionary<Guid, StageStateDto?> stageStates, IReadOnlyDictionary<Guid, InferenceStateDto?> modelStates)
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
                bad is { IsReachable: false } ? L.T("down") : bad is not null ? L.T("error") : states.Count > 0 ? L.T("{0} ms", states.Max(s => s.Milliseconds)) : L.T("not checked"),
                host.Key, "api", LinkOf(host.First().BaseUrl),
                host.Any(s => s.IsDefault) ? [(L.T("Default for steps that name no inference server, and for the conversation"), "workflows")] : [],
                [.. host.SelectMany(s => new[] { (L.T("Base URL"), s.BaseUrl), (L.T("Default model"), s.DefaultModel), (L.T("Key variable"), s.ApiKeyEnvVar ?? L.T("none")) }).Distinct(),
                    .. states.Count > 0 ? new[] { (L.T("Models served"), states.Sum(s => s.Models.Count).ToString(System.Globalization.CultureInfo.InvariantCulture)) } : []],
                bad?.Problem, (L.T("Configure"), "ai")));
        }

        foreach (var stages in projects.SelectMany(p => p.Stages.Where(s => s.ConnectionId is null).Select(s => (p.Project, Stage: s))).GroupBy(x => StageHost(x.Stage), StringComparer.OrdinalIgnoreCase))
        {
            var states = stages.Select(x => stageStates.GetValueOrDefault(x.Stage.Id)).ToList();
            var failed = states.FirstOrDefault(s => s?.IsHealthy == false);
            var first = stages.First().Stage;
            nodes.Add(new NetNode(
                "stage:" + stages.Key, stages.Key, NodeKind.Stage, IsInNetwork(stages.Key),
                failed is not null ? NodeState.Bad : states.Any(s => s?.IsHealthy == true) ? NodeState.Good : NodeState.Unknown,
                failed is not null ? L.T("unhealthy") : states.Any(s => s?.IsHealthy == true) ? L.T("healthy") : L.T("not checked"),
                first.Target ?? first.Address ?? first.Name, "api", StageLink(first),
                [.. stages.Select(x => ($"{x.Project.Name} / {x.Stage.Name}", $"projects/{x.Project.Id}/settings/stages"))],
                [.. stages.SelectMany(x => new[]
                {
                    (x.Stage.Name, L.T("{0}, by {1}", L.Of(x.Stage.Kind), L.Of(x.Stage.ReachedBy))), (L.T("Target"), x.Stage.Target), ("URL", x.Stage.Address), (L.T("Health check"), x.Stage.HealthAddress),
                    (L.T("Version"), stageStates.GetValueOrDefault(x.Stage.Id)?.Version),
                }.Where(f => !string.IsNullOrEmpty(f.Item2)).Select(f => (f.Item1, f.Item2!))).Distinct()],
                failed?.Details) { Projects = [.. stages.Select(x => new PersonDto(x.Project.Id, x.Project.Name)).Distinct()] });
        }

        foreach (var agent in agents.Where(a => a is { Problem: null, SignedInBy: not null and not "own server" }))
        {
            var host = ProviderHost(agent);
            nodes.Add(new NetNode(
                "agent:" + agent.Harness, AgentName(agent.Harness), NodeKind.AgentProvider, false, NodeState.Good, L.T("ready"),
                host, "agents", L.T("https via proxy"), [], [(L.T("Auth"), agent.SignedInBy!), (L.T("Host"), host), (L.T("Egress"), L.T("agent-proxy, allow list"))], null, (L.T("Configure"), "ai")));
        }

        foreach (var connection in connections)
        {
            var kind = KindOf(connection.Kind);
            // A server is as well as the stages on it; the others are asked themselves.
            var states = kind == NodeKind.Stage ? connection.Uses.Select(u => stageStates.GetValueOrDefault(u.Id)).OfType<StageStateDto>().ToList()
                : connectionStates.GetValueOrDefault(connection.Id) is { } own ? [own] : [];
            var state = states.Exists(x => x.IsHealthy == false) ? NodeState.Bad : states.Exists(x => x.IsHealthy == true) ? NodeState.Good : NodeState.Unknown;
            var host = HostOfConnection(connection);
            nodes.Add(new NetNode(
                "connection:" + connection.Id, connection.Name, kind, IsInNetwork(host), state,
                state switch { NodeState.Good => kind == NodeKind.Stage ? L.T("healthy") : L.T("connected"), NodeState.Bad => kind == NodeKind.Stage ? L.T("unhealthy") : L.T("error"), _ => L.T("not checked") },
                host, kind == NodeKind.Stage ? "stages" : "api",
                kind == NodeKind.Stage ? connection.Kind.ToLowerInvariant() : LinkOf(connection.Address ?? string.Empty), [], [], states.Find(x => x.IsHealthy == false)?.Details)
            {
                Projects = connection.ForAllProjects ? null : connection.Projects,
            });
        }

        return nodes;
    }

    public static NetNode Of(DeviceDto device, IReadOnlyList<DeviceDto> all)
    {
        var host = device.Address is null ? null : HostOf(device.Address) ?? device.Address[..Math.Max(0, device.Address.LastIndexOf(':'))];
        var (state, text) = device.MissingSince is { } since ? (NodeState.Bad, L.T("stopped {0}", When.Ago(since)))
            : device.LastReached is not null ? (NodeState.Good, "answers") : (NodeState.Unknown, device.Address is null ? L.T("written down") : L.T("not checked"));
        return new NetNode($"device:{device.Id}", device.Name, NodeKind.Device, host is null || IsInNetwork(host), state, text, device.Address ?? device.Kind, "api",
            device.Address is null ? device.Kind.ToLowerInvariant() : device.Address.Contains("://", StringComparison.Ordinal) ? LinkOf(device.Address) : L.T("tcp :") + device.Address.Split(':')[^1],
            [], [(L.T("Connected with"), string.Join(", ", all.Where(d => device.ConnectedWith.Contains(d.Id)).Select(d => d.Name)))]);
    }

    public static NodeKind KindOf(string connectionKind) => connectionKind switch
    {
        "Ssh" or "Docker" or "Kubernetes" => NodeKind.Stage,
        "Jira" or "Linear" or "YouTrack" or "OpenProject" or "Redmine" or "ServiceNow" or "Webhook" => NodeKind.Tracker,
        "Mcp" => NodeKind.ToolServer,
        "Chat" or "Teams" => NodeKind.Channel,
        _ => NodeKind.CodeHost,
    };

    public static string ScopeOf(ConnectionDto connection) => connection.ForAllProjects ? L.T("All projects")
        : connection.Projects.Count == 0 ? L.T("No project") : string.Join(", ", connection.Projects.Select(p => p.Name));

    /// <summary>The device this page is open on, from what its browser says about itself.</summary>
    public static NetNode Viewer(string userAgent, string address)
    {
        string Find(params (string Mark, string Name)[] marks) => marks.FirstOrDefault(m => userAgent.Contains(m.Mark, StringComparison.OrdinalIgnoreCase)).Name ?? "unknown";
        var system = Find(("Android", "Android"), ("iPhone", "iOS"), ("iPad", "iPadOS"), ("Windows", "Windows"), ("Mac OS", "macOS"), ("Linux", "Linux"));
        var browser = Find(("Edg", "Edge"), ("Firefox", "Firefox"), ("Chrome", "Chrome"), ("Safari", "Safari"));
        return new NetNode("viewer", L.T("You"), NodeKind.Browser, true, NodeState.Good, "online", $"{browser} / {system}", "web", LinkOf(address), [],
            [(L.T("Browser"), browser), (L.T("System"), system), (L.T("Connected to"), address)]);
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
        (_, "own server") => L.T("your model server"),
        _ => L.T("provider of its model"),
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
        Uri.TryCreate(address, UriKind.Absolute, out var uri) && uri.Host.Length > 0 ? $"{uri.Scheme} :{(uri.Port > 0 ? uri.Port : 22)}" : L.T("https :443");

    private static string StageLink(StageDto stage) => stage.ReachedBy == "Pipeline" ? "pipeline" : stage.Address is null ? "https" : LinkOf(stage.Address);

    public static string StageHost(StageDto stage) => (stage.Address is null ? null : HostOf(stage.Address)) ?? stage.Name;

    private static string HostOfConnection(ConnectionDto connection) => connection.Kind switch
    {
        "Ssh" => connection.Address!.Split('@')[^1],
        "Kubernetes" => connection.Address!.Split('/')[0],
        _ => (connection.Address is null ? null : HostOf(connection.Address)) ?? connection.Address ?? connection.Kind switch
        {
            "GitHub" => "github.com",
            "GitLab" => "gitlab.com",
            "Bitbucket" => "bitbucket.org",
            "Linear" => "linear.app",
            "Webhook" => L.T("sends to us"),
            "Chat" or "Teams" => L.T("people read it"),
            _ => "dev.azure.com",
        },
    };
}
