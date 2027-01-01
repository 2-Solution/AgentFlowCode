namespace AgentFlowCode.Infrastructure.Stages;

using System.Collections.Concurrent;
using System.Diagnostics;
using AgentFlowCode.Application.Stages;
using AgentFlowCode.Application.WorkflowModeling;

/// <summary>
/// Sends requests for a while and measures them (ADR 0044). It is part of the
/// system, so target and limits are the ones of the step, not of a script.
/// </summary>
internal static class LoadGenerator
{
    public static async Task<LoadReport> RunAsync(HttpClient http, Uri address, LoadSpec spec, CancellationToken cancellationToken)
    {
        var times = new ConcurrentBag<double>();
        var failures = new ConcurrentDictionary<string, int>();
        var clock = Stopwatch.StartNew();
        var duration = TimeSpan.FromSeconds(spec.Seconds);
        await Task.WhenAll(Enumerable.Range(0, spec.Users).Select(async _ =>
        {
            while (clock.Elapsed < duration)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var start = clock.Elapsed;
                string? failure = null;
                try
                {
                    using var response = await http.GetAsync(address, cancellationToken);
                    failure = (int)response.StatusCode < 400 ? null : $"HTTP {(int)response.StatusCode}";
                }
                catch (HttpRequestException)
                {
                    failure = "no connection";
                }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                {
                    failure = "no answer in time";
                }

                times.Add((clock.Elapsed - start).TotalMilliseconds);
                if (failure is not null)
                {
                    failures.AddOrUpdate(failure, 1, (_, n) => n + 1);
                    await Task.Delay(100, cancellationToken); // No tight loop against a stage that is down.
                }
            }
        }));

        var sorted = times.Order().ToArray();
        double At(double share) => sorted.Length == 0 ? 0 : sorted[Math.Min(sorted.Length - 1, (int)Math.Ceiling(share * sorted.Length) - 1)];
        return new LoadReport(
            sorted.Length, Math.Round(sorted.Length / clock.Elapsed.TotalSeconds, 1), Math.Round(At(.5), 1), Math.Round(At(.95), 1), Math.Round(At(.99), 1),
            sorted.Length == 0 ? 100 : Math.Round(100.0 * failures.Values.Sum() / sorted.Length, 2), failures.ToDictionary());
    }
}
