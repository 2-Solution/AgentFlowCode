namespace AgentFlowCode.Web.Tests;

using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using AgentFlowCode.Application.WorkflowModeling;
using Shouldly;
using Xunit;

/// <summary>Every text of the pages can be said in every language (ADR 0073).</summary>
public sealed partial class LanguageTests
{
    private static readonly string Web = Path.Combine(Root(), "src", "AgentFlowCode.Web");

    private static IEnumerable<string> Sources(string folder, string kind) => Directory.EnumerateFiles(folder, kind, SearchOption.AllDirectories)
        .Where(f => !f.Split(Path.DirectorySeparatorChar).Any(p => p is "obj" or "bin"));

    public static TheoryData<string> Files => [.. Sources(Path.Combine(Web, "Languages"), "*.json").Select(f => Path.GetFileNameWithoutExtension(f)!)];

    [Fact]
    public void NoText_StandsDirectlyInAPage()
    {
        var found = new List<string>();
        foreach (var file in Sources(Web, "*.razor"))
        {
            // The code of a component follows its markup; what it says goes through L as well, but a value looks the same there.
            var source = Regex.Replace(File.ReadAllText(file), @"@\*.*?\*@", m => new string('\n', m.Value.Count(c => c == '\n')), RegexOptions.Singleline);
            var markup = Code().Match(source) is { Success: true } code ? source[..code.Index] : source;
            foreach (var match in Between().Matches(markup).Concat(Attribute().Matches(markup)).Where(m => !Names.Contains(m.Groups[1].Value.Trim())))
            {
                found.Add($"{Path.GetFileName(file)}:{markup[..match.Index].Count(c => c == '\n') + 1} {match.Groups[1].Value.Trim()}");
            }
        }

        found.ShouldBeEmpty("write @L.T(\"...\") around it");
    }

    [Theory]
    [MemberData(nameof(Files))]
    public void Language_SaysEveryText_WithItsValues(string language)
    {
        var said = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(Path.Combine(Web, "Languages", language + ".json")))!;
        var texts = Texts();
        texts.Except(said.Keys).Order(StringComparer.Ordinal).ShouldBeEmpty("no translation");
        said.Keys.Except(texts).Order(StringComparer.Ordinal).ShouldBeEmpty("nothing says this any more");
        said.Where(t => string.IsNullOrWhiteSpace(t.Value) || !Places(t.Key).SetEquals(Places(t.Value))).Select(t => t.Key).ShouldBeEmpty("other values than in English");
    }

    private static HashSet<string> Places(string text) => [.. Place().Matches(text).Select(m => m.Groups[1].Value)];

    /// <summary>What the sources say through L.</summary>
    private static HashSet<string> Texts() => [.. Sources(Web, "*.razor").Concat(Sources(Web, "*.cs")).Where(f => Path.GetFileName(f) != "L.cs").Select(File.ReadAllText)
        .SelectMany(s => Said().Matches(s).Select(m => m.Groups[1].Value).Concat(Counted().Matches(s).SelectMany(m => new[] { m.Groups[1].Value, m.Groups[2].Value })))
        .Select(t => Regex.Unescape(t).Trim())
        .Concat(Messages())
        .Concat(StepCatalog.All.SelectMany(t => new[] { t.Title, t.Hint, t.Group }))
        .Concat(EventKinds.All.Select(k => k.Title))];

    /// <summary>What the API says to a person; the pages find it again by its English text (L.Of).</summary>
    private static IEnumerable<string> Messages() => Sources(Path.Combine(Web, "..", "AgentFlowCode.Api", "Controllers"), "*.cs").Select(File.ReadAllText)
        .SelectMany(s => Message().Matches(s)).SelectMany(m => Literal().Matches(m.Value))
        .Select(m => (Inserted: m.Groups[1].Length > 0, Text: m.Groups[2].Value))
        .Select(m =>
        {
            var at = 0;
            return Regex.Unescape(m.Inserted ? Value().Replace(m.Text, _ => $"{{{at++}}}") : m.Text).Trim();
        })
        .Where(t => Regex.IsMatch(t, @"\p{L}{2,} "));

    private static string Root([System.Runtime.CompilerServices.CallerFilePath] string file = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, "..", ".."));

    /// <summary>Names and examples are the same in every language.</summary>
    private static readonly HashSet<string> Names = ["AgentFlowCode", "SSH", "compose.yaml", "Story", "Docker", "Kubernetes"];

    [GeneratedRegex(@"^@code\b", RegexOptions.Multiline)]
    private static partial Regex Code();

    [GeneratedRegex(@"(?<=[a-z""/]|\s)>([^<>@{}=;()""|&\r\n]*\p{L}{3,}[^<>@{}=;()""|&\r\n]*)<(?=/?[a-zA-Z])")]
    private static partial Regex Between();

    [GeneratedRegex(@"\s(?:title|placeholder|aria-label|alt|Title|Note|Nothing|Label)=""(\p{Lu}[^""@]*)""")]
    private static partial Regex Attribute();

    [GeneratedRegex(@"(?:errors\.Add\(|ValidationProblemDto\(\[)[^;]*;")]
    private static partial Regex Message();

    [GeneratedRegex(@"(\$?)""((?:\{[^{}]*(?:""[^""]*""[^{}]*)*\}|[^""\\{]|\\.)*)""")]
    private static partial Regex Literal();

    [GeneratedRegex(@"\{[^{}]*\}")]
    private static partial Regex Value();

    [GeneratedRegex(@"\bL\.T\(""((?:[^""\\]|\\.)*)""")]
    private static partial Regex Said();

    [GeneratedRegex(@"\bL\.N\([^""]*?, ""((?:[^""\\]|\\.)*)"", ""((?:[^""\\]|\\.)*)""")]
    private static partial Regex Counted();

    [GeneratedRegex(@"(?<!\{)\{(\d+(?::[^}]*)?)\}")]
    private static partial Regex Place();
}
