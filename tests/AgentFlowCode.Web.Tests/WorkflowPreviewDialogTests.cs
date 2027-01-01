namespace AgentFlowCode.Web.Tests;

using AgentFlowCode.Api.Contracts;
using AgentFlowCode.Application.WorkflowModeling;
using AgentFlowCode.Web.Components.Shared;
using Bunit;
using Shouldly;
using Xunit;

/// <summary>
/// Tests for the workflow preview dialog (ADR 0020): the draft renders as
/// the server-side SVG graph with the derivation report; the empty case
/// disables adopt/export and explains why nothing was proposed. No
/// JavaScript interop is involved.
/// </summary>
public sealed class WorkflowPreviewDialogTests
{
    [Fact]
    public void Render_WithDraft_ShowsGraphReportAndActions()
    {
        using var context = NewContext();

        var adoptCalls = 0;
        var exportCalls = 0;
        var nameChanges = new List<string>();
        var cut = context.Render<WorkflowPreviewDialog>(parameters => parameters
            .Add(p => p.Preview, CreatePreview())
            .Add(p => p.WorkflowName, "My repo workflow")
            .Add(p => p.WorkflowNameChanged, v => nameChanges.Add(v))
            .Add(p => p.Adopt, () => adoptCalls++)
            .Add(p => p.Export, () => exportCalls++));

        cut.Markup.ShouldContain("Derived workflow preview");
        cut.FindAll(".flow-node").Count.ShouldBe(2);
        cut.FindAll("g.diagram-link").Count.ShouldBe(1);
        cut.FindAll(".af-table tbody tr").Count.ShouldBe(2);
        cut.Markup.ShouldContain("my-repo/.claude/skills/demo/SKILL.md");
        cut.Markup.ShouldContain("skill");

        var buttons = cut.FindAll("button");
        buttons.First(b => b.TextContent.Contains("Adopt")).HasAttribute("disabled").ShouldBeFalse();
        buttons.First(b => b.TextContent.Contains("Export")).HasAttribute("disabled").ShouldBeFalse();

        cut.Find("#preview-workflow-name").Input("Renamed workflow");
        nameChanges.ShouldContain("Renamed workflow");

        cut.Find("button.btn-primary").Click();
        adoptCalls.ShouldBe(1);
        exportCalls.ShouldBe(0);
    }

    [Fact]
    public void Render_WithoutDraft_DisablesActionsAndExplains()
    {
        using var context = NewContext();

        var adoptCalls = 0;
        var cut = context.Render<WorkflowPreviewDialog>(parameters => parameters
            .Add(p => p.Preview, new WorkflowPreviewResponseDto(
                false, CreateSpec(), null, null, [], false, null))
            .Add(p => p.WorkflowName, "Empty")
            .Add(p => p.Adopt, () => adoptCalls++));

        cut.Markup.ShouldContain("No recognizable material");
        cut.FindAll("svg .graph-node").Count.ShouldBe(0);

        var buttons = cut.FindAll("button");
        buttons.First(b => b.TextContent.Contains("Adopt")).HasAttribute("disabled").ShouldBeTrue();
        buttons.First(b => b.TextContent.Contains("Export")).HasAttribute("disabled").ShouldBeTrue();
    }

    [Fact]
    public void Render_WhileBusy_DisablesAllWorkflowButtons()
    {
        using var context = NewContext();

        var cut = context.Render<WorkflowPreviewDialog>(parameters => parameters
            .Add(p => p.Preview, CreatePreview())
            .Add(p => p.WorkflowName, "Busy")
            .Add(p => p.Busy, true));

        // The embedded run canvas (issue #10) contributes its own view
        // controls, which stay enabled while busy — they only navigate the
        // camera. The workflow actions themselves must all be disabled.
        var workflowButtons = cut.FindAll(".card > div > button, .card > div > button.btn");
        workflowButtons.ShouldNotBeEmpty();
        workflowButtons.All(b => b.HasAttribute("disabled")).ShouldBeTrue();
        cut.Markup.ShouldContain("Working...");
    }

    [Fact]
    public void Render_WithRefinementNote_ShowsItAsHint()
    {
        using var context = NewContext();

        var preview = CreatePreview() with
        {
            RefinedByLlm = true,
            RefinementNote = "Refined via inference system 'local-llm'.",
        };
        var cut = context.Render<WorkflowPreviewDialog>(parameters => parameters
            .Add(p => p.Preview, preview)
            .Add(p => p.WorkflowName, "Refined"));

        cut.Markup.ShouldContain("Refined via inference system 'local-llm'.");
    }

    private static WorkflowPreviewResponseDto CreatePreview() => new(
        true,
        CreateSpec(),
        "kind: Workflow\nid: my-repo-workflow\n",
        CreateGraph(),
        [
            new WorkflowDerivationReportEntryDto(
                "my-repo/.claude/skills/demo/SKILL.md", "skill", "strong",
                "demo-skill", "Demo skill", "Skill proposes an agent action."),
            new WorkflowDerivationReportEntryDto(
                "my-repo/CONTRIBUTING.md", "contributing", "weak",
                "contribution-gate", "Contribution gate", "Weak signal for a gate stage."),
        ],
        false,
        null);

    private static WorkflowSpec CreateSpec() => new(
        "my-repo-workflow",
        "Derived workflow: my-repo",
        "Draft derived deterministically from the repository's agent guidelines and pipeline definitions (ADR 0020).",
        "OnTaskCreated",
        null,
        [
            new WorkflowNodeSpec("demo-skill", "Demo skill", "demo-skill", "demo-skill", "stub", null, null),
            new WorkflowNodeSpec("contribution-gate", "Contribution gate", "contribution-gate", "contribution-gate", "stub", null, null),
        ]);

    private static GraphDto CreateGraph() => new(
        WorkflowId: "my-repo-workflow",
        Title: "Derived workflow: my-repo",
        Description: "Draft",
        TriggerKind: "OnTaskCreated",
        Nodes:
        [
            new GraphNodeDto("demo-skill", "Demo skill", "demo-skill", "demo-skill", "stub", false, "Pending"),
            new GraphNodeDto("contribution-gate", "Contribution gate", "contribution-gate", "contribution-gate", "stub", false, "Pending"),
        ],
        Edges: [new GraphEdgeDto("demo-skill", "contribution-gate", null, false)],
        Mermaid: "flowchart TD\n    n_demo[Demo skill]");

    private static BunitContext NewContext()
    {
        var context = new BunitContext();
        CanvasTestInterop.StubViewportMeasurement(context);
        return context;
    }
}
