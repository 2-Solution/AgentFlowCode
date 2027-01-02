namespace AgentFlowCode.Application.Backlogs;

using System.Text.RegularExpressions;
using AgentFlowCode.Domain;

/// <summary>How the items of a backlog belong together (ADR 0061).</summary>
public static partial class BacklogLinks
{
    /// <summary>
    /// The items each one is linked with, from both sides: what the tracker links, and
    /// what a description names. Parents, parts and order are kept apart from it.
    /// </summary>
    public static IReadOnlyDictionary<Guid, HashSet<Guid>> Of(IReadOnlyList<BacklogItem> items)
    {
        var links = items.ToDictionary(i => i.Id, _ => new HashSet<Guid>());
        var byKey = items.Where(i => i.ExternalId is not null).ToDictionary(i => i.ExternalId!, StringComparer.OrdinalIgnoreCase);
        foreach (var item in items)
        {
            var named = Key().Matches(item.Description ?? string.Empty).Select(m => m.Value);
            foreach (var other in item.LinkKeys.Concat(named).Select(k => byKey.GetValueOrDefault(GithubBoard.Within(item.ExternalId ?? string.Empty, k))).OfType<BacklogItem>())
            {
                if (other.Id != item.Id && other.ParentId != item.Id && item.ParentId != other.Id)
                {
                    links[item.Id].Add(other.Id);
                    links[other.Id].Add(item.Id);
                }
            }
        }

        return links;
    }

    /// <summary>The tickets of the same project that a text names; "OPS-3" in a ticket of SHOP is not one of them.</summary>
    public static IReadOnlyList<string> NamedIn(string? text, string own)
    {
        static string Project(string key) => key.Contains('#') ? "#" : key[..Math.Max(key.LastIndexOf('-'), 0)];
        return [.. Key().Matches(text ?? string.Empty).Select(m => m.Value).Where(k => Project(k).Equals(Project(own), StringComparison.OrdinalIgnoreCase))
            .Select(k => GithubBoard.Within(own, k)).Distinct(StringComparer.OrdinalIgnoreCase).Take(50)];
    }

    /// <summary>An item cannot be a part of itself, also not around a few corners.</summary>
    public static bool MayBePartOf(Guid item, Guid parent, IReadOnlyList<BacklogItem> items)
    {
        var parents = items.ToDictionary(i => i.Id, i => i.ParentId);
        var seen = new HashSet<Guid>();
        for (Guid? at = parent; at is { } id; at = parents[id])
        {
            if (id == item || !parents.ContainsKey(id) || !seen.Add(id))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Where the ticket is seen in its tracker; null when that is not known.</summary>
    public static string? AddressOf(ProjectBacklog backlog, BacklogItem item)
    {
        if (item.ExternalId is not { Length: > 0 } key)
        {
            return null;
        }

        var number = key[(key.IndexOf('#') + 1)..];
        var place = backlog.ProjectKey?.Trim().Trim('/');
        var server = TrackerToken.Server(backlog);
        var address = backlog.SourceType switch
        {
            BacklogSourceType.GitHub when GithubBoard.Issue(key) is { } issue => $"{(server is null ? "https://github.com" : new Uri(GithubBoard.Api(backlog)).Host is "api.github.com" ? "https://github.com" : server)}/{issue.Owner}/{issue.Repository}/issues/{number}",
            BacklogSourceType.GitHub => $"{server ?? "https://github.com"}/{place}/issues/{number}".Replace("https://api.github.com/", "https://github.com/", StringComparison.Ordinal),
            BacklogSourceType.GitLab => $"{server ?? "https://gitlab.com"}/{place}/-/issues/{number}",
            BacklogSourceType.AzureDevOps => AzureDevOpsBacklogSource.ProjectUrl(backlog) is { } project ? $"{project}_workitems/edit/{number}" : null,
            BacklogSourceType.Jira when server is not null => $"{server}/browse/{key}",
            BacklogSourceType.Gitea when server is not null => $"{server}/{place}/issues/{number}",
            BacklogSourceType.YouTrack when server is not null => $"{server}/issue/{key}",
            BacklogSourceType.OpenProject when server is not null => $"{server}/work_packages/{number}",
            BacklogSourceType.Redmine when server is not null => $"{server}/issues/{number}",
            _ => null, // The address at Linear names the workspace, which is not known here.
        };
        return Uri.TryCreate(address, UriKind.Absolute, out var uri) && uri.Scheme is "https" or "http" ? address : null;
    }

    /// <summary>"#12", "AB#12" or "SHOP-12"; not a part of an address or a longer word.</summary>
    [GeneratedRegex(@"(?<![\w&/#-])(?:(?:AB)?#\d+|[A-Za-z][A-Za-z0-9_]*-\d+)(?![\w-])")]
    private static partial Regex Key();
}
