namespace AgentFlowCode.Application.Execution;

using AgentFlowCode.Domain;

/// <summary>
/// The finished steps of one run (ADR 0039). A step that is in the journal is
/// not done again: when a run is resumed, the workflow is played from the start
/// and every finished step gives its old answer.
/// </summary>
public sealed class RunJournal(Guid runId, IEnumerable<RunStep> finished, Func<RunStep, Task> save)
{
    private readonly Dictionary<(string, int), RunStep> finished = finished.ToDictionary(s => (s.NodeId, s.Number));
    private readonly Dictionary<string, int> started = [];
    private readonly Lock gate = new();

    public async Task<string> RunAsync(string nodeId, string briefing, Func<Task<string>> work)
    {
        int number;
        RunStep? known;
        lock (this.gate)
        {
            number = this.started[nodeId] = this.started.GetValueOrDefault(nodeId) + 1;
            this.finished.TryGetValue((nodeId, number), out known);
        }

        if (known is not null)
        {
            return known.Answer;
        }

        var startedAt = DateTimeOffset.UtcNow;
        var answer = await work();
        await save(new RunStep
        {
            RunId = runId,
            NodeId = nodeId,
            Number = number,
            Briefing = briefing,
            Answer = answer,
            StartedAt = startedAt,
            CompletedAt = DateTimeOffset.UtcNow,
        });
        return answer;
    }
}
