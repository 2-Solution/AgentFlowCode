namespace AgentFlowCode.Application.Stages;

using System.Text;
using System.Text.Json;
using AgentFlowCode.Domain;

/// <summary>
/// The workflow a release started by a person runs (issue #81). It stands in the
/// catalog like every other one, so a project can change it; only one nobody
/// touched follows the rules of its stage.
/// </summary>
public static class ReleaseWorkflow
{
    public static string IdOf(ProjectStage stage) => $"release-{stage.Id.ToString("N")[..12]}";

    public static string YamlOf(ProjectStage stage) => Yaml(
        IdOf(stage), stage.Name, stage.NeedsApproval, HasAddress(stage), HasAddress(stage) && CanGoBack(stage));

    /// <summary>True when it is as the system wrote it, whatever the stage was called and its rules were then.</summary>
    public static bool IsUntouched(ProjectStage stage, string yaml, string? stageThen) =>
        stageThen is not null && Enumerable.Range(0, 8).Any(n => Yaml(IdOf(stage), stageThen, (n & 1) > 0, (n & 2) > 0, (n & 4) > 0) == yaml);

    private static bool HasAddress(ProjectStage stage) => (stage.HealthAddress ?? stage.Address) is not null;

    private static bool CanGoBack(ProjectStage stage) => stage.ReachedBy == StageReach.Pipeline || !string.IsNullOrWhiteSpace(stage.RollbackCommand);

    private static string Yaml(string id, string stage, bool approval, bool verify, bool back)
    {
        static string Quoted(string text) => JsonSerializer.Serialize(text); // A string of JSON is one of YAML, too.
        var name = Quoted(stage);
        var yaml = new StringBuilder($"kind: Workflow\nid: {id}\ntitle: {Quoted($"Release to {stage}")}\ntrigger:\n  kind: OnTaskCreated\nactions:\n");
        if (approval)
        {
            yaml.Append($"  - kind: InvokeAgent\n    id: approval\n    title: Approve the release\n    agent: {{ name: approval, role: approval, harness: stub }}\n    question:\n      prompt: {Quoted($"Release this to {stage}?")}\n      choices: [approve, reject]\n      default: reject\n      mode: ask\n");
        }

        yaml.Append($"  - kind: System\n    id: release\n    title: Release\n    run: deploy\n    stage: {name}\n");
        if (verify)
        {
            yaml.Append($"  - kind: System\n    id: verify\n    title: Verify\n    run: verifyStage\n    stage: {name}\n{(back ? "    onFailure: back\n    maxLoops: 1\n    next: end\n" : string.Empty)}");
        }

        if (verify && back)
        {
            yaml.Append($"  - kind: System\n    id: back\n    title: Roll back\n    run: rollback\n    stage: {name}\n");
        }

        return yaml.ToString();
    }
}
