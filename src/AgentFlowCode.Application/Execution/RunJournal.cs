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
    private readonly Dictionary<string, (int Number, string Briefing, DateTimeOffset StartedAt)> failed = [];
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
            return known.IsFailed ? throw new InvalidOperationException(known.Answer) : known.Answer;
        }

        var startedAt = DateTimeOffset.UtcNow;
        string answer;
        try
        {
            answer = await work();
        }
        catch
        {
            lock (this.gate)
            {
                this.failed[nodeId] = (number, briefing, startedAt);
            }

            throw;
        }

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

    /// <summary>Keeps a failure the workflow goes on from, so a resumed run takes the same way.</summary>
    public async Task KeepFailureAsync(string nodeId, string reason)
    {
        (int Number, string Briefing, DateTimeOffset StartedAt) step;
        lock (this.gate)
        {
            if (!this.failed.Remove(nodeId, out step))
            {
                return; // It failed before its work began, and will again.
            }
        }

        await save(new RunStep
        {
            RunId = runId,
            NodeId = nodeId,
            Number = step.Number,
            Briefing = step.Briefing,
            Answer = reason,
            IsFailed = true,
            StartedAt = step.StartedAt,
            CompletedAt = DateTimeOffset.UtcNow,
        });
    }
}
