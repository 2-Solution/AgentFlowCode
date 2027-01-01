namespace AgentFlowCode.Web.Services;

using System.Net;
using AgentFlowCode.Api.Contracts;

public enum DeviceArt
{
    Server,
    Computer,
    Phone,
    Model,
    Stage,
    Service,
}

public enum DeviceState
{
    /// <summary>Nobody asked it.</summary>
    Unknown,
    Good,
    Off,
    Bad,
}

/// <param name="Uses">What works with it, each with a page to go to.</param>
/// <param name="Facts">For people who want the technical side.</param>
public sealed record Device(
    string Key, string Name, DeviceArt Art, bool InNetwork, DeviceState State, string StateText, string About,
    IReadOnlyList<(string Text, string Href)> Uses, IReadOnlyList<(string Name, string Value)> Facts, (string Text, string Href)? Manage = null);

public sealed record ProjectSetup(ProjectDetailDto Project, IReadOnlyList<StageDto> Stages);

/// <summary>
/// Reads the picture of the resources from what is set up already (ADR 0051):
/// nothing is entered twice and nothing is shown that is not there.
/// </summary>
public static class Surroundings
{
    public const string ServerKey = "server";

    public static IReadOnlyList<Device> Of(
        IReadOnlyList<InferenceSystemDto> systems, IReadOnlyList<AgentSignInDto> agents, IReadOnlyList<ProjectSetup> projects,
        IReadOnlyDictionary<Guid, string> repositoryStates, IReadOnlyDictionary<Guid, StageStateDto?> stageStates)
    {
        var local = projects.SelectMany(p => p.Project.Repositories.Where(r => r.SourceType == "LocalGit").Select(r => (p.Project, Repository: r))).ToList();
        var devices = new List<Device>
        {
            new(ServerKey, "Your server", DeviceArt.Server, true, DeviceState.Good, "Running",
                "AgentFlowCode runs here, and the agents work here on copies of your code.",
                [.. local.Select(x => ($"{x.Repository.Name} ({x.Project.Name})", $"projects/{x.Project.Id}"))],
                [.. local.Select(x => (x.Repository.Name, x.Repository.Location))], ("Coding agents", "agents")),
        };

        foreach (var host in systems.GroupBy(s => HostOf(s.BaseUrl) ?? s.Name, StringComparer.OrdinalIgnoreCase))
        {
            var models = host.Select(s => s.DefaultModel).Where(m => m.Length > 0).Distinct().ToList();
            var isDefault = host.Any(s => s.IsDefault);
            devices.Add(new Device(
                "model:" + host.Key, string.Join(", ", host.Select(s => s.Name)), DeviceArt.Model, IsInNetwork(host.Key), DeviceState.Unknown, "Set up",
                IsInNetwork(host.Key) ? "Runs AI models in your own network. What they read stays with you." : "Runs AI models at a provider.",
                isDefault ? [("Used by every step that names no other model", "workflows")] : [],
                [("Address", host.Key), .. models.Select(m => ("Model", m))], ("Inference systems", "inference-systems")));
        }

        foreach (var stages in projects.SelectMany(p => p.Stages.Select(s => (p.Project, Stage: s))).GroupBy(x => StageHost(x.Stage), StringComparer.OrdinalIgnoreCase))
        {
            var states = stages.Select(x => stageStates.GetValueOrDefault(x.Stage.Id)?.IsHealthy).ToList();
            var (state, text) = states.Contains(false) ? (DeviceState.Bad, "Does not answer")
                : states.Contains(true) ? (DeviceState.Good, "Answers") : (DeviceState.Unknown, "Not checked");
            devices.Add(new Device(
                "stage:" + stages.Key, stages.Key, DeviceArt.Stage, IsInNetwork(stages.Key), state, text,
                stages.Any(x => x.Stage.Kind == "Production") ? "Your users work with what runs here." : "For trying things out before your users see them.",
                [.. stages.Select(x => ($"{x.Project.Name}: {x.Stage.Name}", $"projects/{x.Project.Id}"))],
                [.. stages.SelectMany(x => new[] { ("Reached by", x.Stage.ReachedBy), ("Address", x.Stage.Address ?? "-") }).Distinct()]));
        }

        foreach (var agent in agents.Where(a => a.Problem is not null || a.SignedInBy is not null))
        {
            devices.Add(new Device(
                "agent:" + agent.Harness, AgentName(agent.Harness), DeviceArt.Service, false,
                agent.Problem is null ? DeviceState.Good : DeviceState.Bad, agent.Problem is null ? "Signed in" : "Not available",
                agent.Problem ?? "Writes and checks code for you. It is sent the code of its task.", [],
                agent.SignedInBy is null ? [] : [("Signed in by", agent.SignedInBy)], ("Coding agents", "agents")));
        }

        foreach (var host in projects.SelectMany(p => p.Project.Repositories.Where(r => r.SourceType != "LocalGit").Select(r => (p.Project, Repository: r)))
            .GroupBy(x => HostOf(x.Repository.Location) ?? CodeHost(x.Repository.SourceType), StringComparer.OrdinalIgnoreCase))
        {
            var states = host.Select(x => repositoryStates.GetValueOrDefault(x.Repository.Id)).ToList();
            var bad = states.FirstOrDefault(s => s is "misconfigured" or "unreachable" || s?.StartsWith("http_", StringComparison.Ordinal) == true);
            devices.Add(new Device(
                "code:" + host.Key, CodeHost(host.First().Repository.SourceType), DeviceArt.Service, IsInNetwork(host.Key),
                bad is not null ? DeviceState.Bad : states.Contains("connected") ? DeviceState.Good : DeviceState.Unknown,
                bad is not null ? "No connection" : states.Contains("connected") ? "Connected" : "Not checked",
                "Keeps your code and its history.",
                [.. host.Select(x => ($"{x.Repository.Name} ({x.Project.Name})", $"projects/{x.Project.Id}"))],
                [("Address", host.Key), .. bad is null ? Array.Empty<(string, string)>() : [("Problem", bad)]]));
        }

        return devices;
    }

    /// <summary>The device this page is open on, from what its browser says about itself.</summary>
    public static Device Viewer(string userAgent)
    {
        var isPhone = userAgent.Contains("Mobi", StringComparison.OrdinalIgnoreCase) || userAgent.Contains("Android", StringComparison.OrdinalIgnoreCase);
        return new Device("viewer", isPhone ? "Your phone" : "Your computer", isPhone ? DeviceArt.Phone : DeviceArt.Computer, true,
            DeviceState.Good, "You are here", "You are looking at this page with it right now.", [], []);
    }

    public static string AgentName(string harness) => harness switch
    {
        "claude" => "Claude Code",
        "codex" => "Codex",
        "copilot" => "GitHub Copilot",
        _ => harness,
    };

    private static string? HostOf(string address) =>
        Uri.TryCreate(address, UriKind.Absolute, out var uri) && uri.Host.Length > 0 ? uri.Host : null;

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
