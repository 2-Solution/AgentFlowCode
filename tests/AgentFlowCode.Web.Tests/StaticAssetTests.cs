namespace AgentFlowCode.Web.Tests;

using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Shouldly;
using Xunit;

/// <summary>Guards for browser files no component test notices (issue #17, ADR 0030).</summary>
public sealed partial class StaticAssetTests
{
    [Fact]
    public void DiagramLibrary_ShipsItsScriptInAFormTheHostServes()
    {
        // Z.Blazor.Diagrams 3.0.5 answered 404 for its script, which ended
        // the circuit of every page with a canvas.
        var manifest = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "AgentFlowCode.Web.staticwebassets.runtime.json"));

        manifest.ShouldContain("Z.Blazor.Diagrams");
        manifest.ShouldContain("\"script.js\"");
    }

    [Fact]
    public void RunLook_UsesOnlyDefinedTokens()
    {
        // An undefined token switches a rule off silently: without its
        // times the handoff capsule stood still.
        var web = Path.Combine(Path.GetDirectoryName(ThisFile())!, "..", "..", "src", "AgentFlowCode.Web");
        var look = File.ReadAllText(Path.Combine(web, "wwwroot", "agentflow-look.css"));
        var components = Directory.EnumerateFiles(Path.Combine(web, "Components", "Shared"), "*.razor").Select(File.ReadAllText);
        var defined = Definition().Matches(look + string.Concat(components)).Select(m => m.Groups[1].Value).ToHashSet();
        defined.UnionWith(Definition().Matches(File.ReadAllText(Path.Combine(web, "wwwroot", "app.css"))).Select(m => m.Groups[1].Value));

        Use().Matches(look).Select(m => m.Groups[1].Value).Distinct().Where(u => !defined.Contains(u)).ShouldBeEmpty();
    }

    private static string ThisFile([CallerFilePath] string path = "") => path;

    [GeneratedRegex(@"(--[\w-]+)\s*:")]
    private static partial Regex Definition();

    [GeneratedRegex(@"var\((--[\w-]+)\)")]
    private static partial Regex Use();
}
