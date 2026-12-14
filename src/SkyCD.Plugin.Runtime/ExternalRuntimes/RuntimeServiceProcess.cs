using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Services;

namespace SkyCD.Plugin.Runtime.ExternalRuntimes;

internal sealed class RuntimeServiceProcess : IRuntimeServiceHandle
{
    private CancellationTokenSource? stop;

    internal RuntimeServiceProcess(Process process, ProcessStartInfo start)
    {
        var source = new CancellationTokenSource();
        stop = source;
        Completion = SuperviseAsync(process, start, source.Token);
    }

    public Task Completion { get; }

    public async ValueTask DisposeAsync()
    {
        using var source = Interlocked.Exchange(ref stop, null);
        source?.Cancel();
        await Completion.ConfigureAwait(false);
    }

    private static async Task SuperviseAsync(Process process, ProcessStartInfo start, CancellationToken cancellationToken)
    {
        var delay = TimeSpan.FromSeconds(1);
        while (true)
        {
            var startedAt = Stopwatch.GetTimestamp();
            using (process)
            {
                try
                {
                    await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
                    if (process.ExitCode == 0) return;
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    await RuntimeProcess.StopAsync(process).ConfigureAwait(false);
                    return;
                }
            }

            if (Stopwatch.GetElapsedTime(startedAt) >= TimeSpan.FromMinutes(1))
                delay = TimeSpan.FromSeconds(1);

            Process? restarted;
            do
            {
                try { await Task.Delay(delay, cancellationToken).ConfigureAwait(false); }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { return; }
                delay = TimeSpan.FromSeconds(Math.Min(delay.TotalSeconds * 2, 30));
                restarted = cancellationToken.IsCancellationRequested ? null : RuntimeProcess.TryStart(start);
            } while (restarted is null && !cancellationToken.IsCancellationRequested);

            if (restarted is null) return;
            process = restarted;
        }
    }
}
