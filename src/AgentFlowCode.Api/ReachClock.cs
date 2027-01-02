namespace AgentFlowCode.Api;

using System.Net.Sockets;
using AgentFlowCode.Application.Devices;
using AgentFlowCode.Application.Stages;
using AgentFlowCode.Application.Stores;

/// <summary>Asks now and then whether stages, connections and devices answer, and keeps since when they do not (ADR 0070).</summary>
public sealed class ReachClock(
    IDeviceStore devices, IStageTypeStore stages, IStageAccess access, IConnectionStore store, Connections connections,
    IHostApplicationLifetime lifetime, IConfiguration configuration, ILogger<ReachClock> logger) : BackgroundService
{
    private const int AtOnce = 4;
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var minutes = configuration.GetValue("Reach:Minutes", 5.0);
        if (minutes <= 0)
        {
            return;
        }

        try
        {
            // The web host brings the database up to date first.
            var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            await using var _ = lifetime.ApplicationStarted.Register(started.SetResult);
            await started.Task.WaitAsync(stoppingToken);

            using var timer = new PeriodicTimer(TimeSpan.FromMinutes(minutes));
            do
            {
                try
                {
                    await this.LookAsync(stoppingToken);
                }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    logger.LogError(e, "Could not look what answers");
                }
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException)
        {
            // The server stops.
        }
    }

    public async Task LookAsync(CancellationToken cancellationToken)
    {
        Dictionary<string, Func<CancellationToken, Task<bool?>>> asks = [];
        foreach (var stage in (await stages.ListStagesAsync(cancellationToken)).Where(s => (s.HealthAddress ?? s.Address) is not null))
        {
            asks[$"stage:{stage.Id}"] = async ct => (await access.LookAsync(stage, ct)).IsHealthy;
        }

        foreach (var connection in await store.ListAsync(cancellationToken))
        {
            asks[$"connection:{connection.Id}"] = async ct => (await connections.LookAsync(connection, ct)).Answers;
        }

        foreach (var device in await devices.ListAsync(cancellationToken))
        {
            if (device.Address is not null && DeviceAddress.Read(device.Address) is var (host, port))
            {
                asks[$"device:{device.Id}"] = async ct => await KnockAsync(host, port, ct);
            }
        }

        await devices.KeepMarksAsync(asks.Keys, cancellationToken);
        await Parallel.ForEachAsync(asks, new ParallelOptions { MaxDegreeOfParallelism = AtOnce, CancellationToken = cancellationToken }, async (ask, ct) =>
        {
            bool? answers;
            try
            {
                answers = await ask.Value(ct).WaitAsync(Patience * 2, ct);
            }
            catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                answers = false;
            }

            if (answers is { } known)
            {
                await devices.MarkAsync(ask.Key, known, DateTimeOffset.UtcNow, ct);
            }
        });
    }

    /// <summary>A port that opens is enough: what runs there does not matter.</summary>
    private static async Task<bool> KnockAsync(string host, int port, CancellationToken cancellationToken)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        stop.CancelAfter(Patience);
        using var client = new TcpClient();
        try
        {
            await client.ConnectAsync(host, port, stop.Token);
            return true;
        }
        catch (Exception e) when (e is SocketException || (e is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            return false;
        }
    }
}
