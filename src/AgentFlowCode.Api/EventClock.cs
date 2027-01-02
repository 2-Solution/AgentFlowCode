namespace AgentFlowCode.Api;

using AgentFlowCode.Application.Events;

/// <summary>Looks again and again whether something happened that starts a workflow (ADR 0065).</summary>
public sealed class EventClock(EventWatcher watcher, IHostApplicationLifetime lifetime, IConfiguration configuration, ILogger<EventClock> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var seconds = configuration.GetValue("Events:Seconds", 30);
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
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(seconds));
            for (var round = 0; ; round++)
            {
                try
                {
                    await watcher.LookAsync(alsoOutside: round % 4 == 0, stoppingToken); // Other servers are asked less often.
                }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    logger.LogError(e, "Events could not be looked at");
                }

                await timer.WaitForNextTickAsync(stoppingToken);
            }
        }
        catch (OperationCanceledException)
        {
            // The server stops.
        }
    }
}
