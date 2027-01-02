namespace AgentFlowCode.Api;

using AgentFlowCode.Application.Processes;

/// <summary>Looks again and again whether a ticket can go on in its process, and whether recurring work is due (ADR 0068).</summary>
public sealed class ProcessClock(ProcessDesk desk, RecurringDesk recurring, IHostApplicationLifetime lifetime, IConfiguration configuration, ILogger<ProcessClock> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var seconds = configuration.GetValue("Processes:Seconds", 10);
        if (seconds <= 0)
        {
            return;
        }

        try
        {
            // The web host brings the database up to date first.
            var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            await using var _ = lifetime.ApplicationStarted.Register(started.SetResult);
            await started.Task.WaitAsync(stoppingToken);

            // Two loops: the check of recurring work may take minutes.
            await Task.WhenAll(
                this.RepeatAsync(seconds, _ => desk.LookAsync(stoppingToken), stoppingToken),
                this.RepeatAsync(seconds, round => recurring.LookAsync(alsoOutside: round % 12 == 0, stoppingToken), stoppingToken));
        }
        catch (OperationCanceledException)
        {
            // The server stops.
        }
    }

    private async Task RepeatAsync(int seconds, Func<int, Task> look, CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(seconds));
        for (var round = 0; ; round++)
        {
            try
            {
                await look(round);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                logger.LogError(e, "The processes could not go on");
            }

            await timer.WaitForNextTickAsync(stoppingToken);
        }
    }
}
