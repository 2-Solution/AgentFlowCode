namespace AgentFlowCode.Application.Execution;

using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

/// <summary>A part of the work one implementer can do on its own.</summary>
/// <param name="Files">What it will probably touch.</param>
/// <param name="DependsOn">Titles of the packages that must be there before.</param>
public sealed record WorkPackage(
    [property: JsonRequired] string Title, [property: JsonRequired] string Task, IReadOnlyList<string>? Files = null, IReadOnlyList<string>? DependsOn = null);

/// <summary>Splits work among several implementers (ADR 0048).</summary>
public static partial class WorkPackages
{
    public const int Max = 10;
    public const int MaxParallel = 5;

    public const string Instruction = """
        Several implementers can work at the same time, each in a copy of its own.
        Split the work into at most 10 packages that can be built and checked on
        their own, and add them in exactly this form:
        ```work-packages
        {"packages":[{"title":"short name","task":"what to do and how it is checked","files":["src/a.cs"],"dependsOn":["title of another package"]}]}
        ```
        Packages that change the same files must depend on each other. Use one
        package when the work does not split well; small work never does.
        """;

    /// <summary>The packages of an answer; empty when there are none to read, then one implementer does all.</summary>
    public static IReadOnlyList<WorkPackage> Read(string answer)
    {
        if (Block().Matches(answer).LastOrDefault() is not { } match)
        {
            return [];
        }

        try
        {
            var packages = JsonSerializer.Deserialize<Plan>(match.Groups["json"].Value, JsonSerializerOptions.Web)?.Packages ?? [];
            return packages.Count > Max || packages.Any(p => p is null || string.IsNullOrWhiteSpace(p.Title) || string.IsNullOrWhiteSpace(p.Task))
                || packages.DistinctBy(p => p.Title, StringComparer.OrdinalIgnoreCase).Count() != packages.Count ? [] : packages;
        }
        catch (JsonException)
        {
            return [];
        }
    }

    /// <summary>
    /// What can be done at the same time, one group after the other. Packages
    /// with a common file never share a group, whatever the plan says; a circle
    /// of dependencies is worked off one by one.
    /// </summary>
    public static IReadOnlyList<IReadOnlyList<WorkPackage>> Groups(IReadOnlyList<WorkPackage> packages)
    {
        var open = packages.ToList();
        var groups = new List<IReadOnlyList<WorkPackage>>();
        while (open.Count > 0)
        {
            var group = new List<WorkPackage>();
            var files = new HashSet<string>(StringComparer.Ordinal);
            foreach (var package in open)
            {
                var waits = (package.DependsOn ?? []).Any(d => open.Any(o => o != package && string.Equals(o.Title, d, StringComparison.OrdinalIgnoreCase)));
                if (!waits && !(package.Files ?? []).Any(files.Contains))
                {
                    group.Add(package);
                    files.UnionWith(package.Files ?? []);
                }
            }

            if (group.Count == 0)
            {
                group.Add(open[0]);
            }

            open.RemoveAll(group.Contains);
            groups.Add(group);
        }

        return groups;
    }

    private sealed record Plan(List<WorkPackage>? Packages);

    [GeneratedRegex(@"```work-packages\s*\n(?<json>.*?)\n\s*```", RegexOptions.Singleline | RegexOptions.CultureInvariant)]
    private static partial Regex Block();
}
