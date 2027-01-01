namespace AgentFlowCode.Api;

using AgentFlowCode.Application.Orchestration;

/// <summary>Goes on with the runs a restart interrupted (ADR 0039).</summary>
public sealed class RunRecovery(OrchestrationService orchestration, IHostApplicationLifetime lifetime, ILogger<RunRecovery> logger) : BackgroundService
{
    public override Task StopAsync(CancellationToken cancellationToken)
    {
        orchestration.Stop();
        return base.StopAsync(cancellationToken);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            // Hosted services start before the web host, and that one brings the database up to date.
            var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            await using var _ = lifetime.ApplicationStarted.Register(started.SetResult);
            await started.Task.WaitAsync(stoppingToken);
            await orchestration.ResumeOpenRunsAsync(stoppingToken);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            logger.LogError(e, "Interrupted runs could not be read");
        }
    }
}
