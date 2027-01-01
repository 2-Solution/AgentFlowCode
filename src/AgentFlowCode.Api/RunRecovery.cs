namespace AgentFlowCode.Api;

using AgentFlowCode.Application.Orchestration;

/// <summary>Goes on with the runs a restart interrupted (ADR 0039).</summary>
public sealed class RunRecovery(OrchestrationService orchestration, ILogger<RunRecovery> logger) : BackgroundService
{
    public override Task StopAsync(CancellationToken cancellationToken)
    {
        orchestration.Stop();
        return base.StopAsync(cancellationToken);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Yield(); // The API answers meanwhile.
        try
        {
            await orchestration.ResumeOpenRunsAsync(stoppingToken);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            logger.LogError(e, "Interrupted runs could not be read");
        }
    }
}
