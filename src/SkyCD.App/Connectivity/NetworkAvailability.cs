using System;
using System.Net.NetworkInformation;
using System.Threading;
using System.Threading.Tasks;

using SkyCD.SDK.Networking;

namespace SkyCD.App.Connectivity;

/// <summary>Shares the OS network signal. An available interface does not guarantee service reachability.</summary>
internal sealed class NetworkAvailability : INetworkAvailability
{
    private static readonly Lazy<NetworkAvailability> Platform = new(CreatePlatformMonitor);
    private readonly object gate = new();
    private TaskCompletionSource<CancellationToken> online = NewSignal();
    private CancellationTokenSource? connection;

    internal NetworkAvailability(bool isOnline) => SetOnline(isOnline);

    public static NetworkAvailability Current => Platform.Value;

    public event EventHandler? ChangedState;

    public bool IsOnline
    {
        get
        {
            lock (gate)
            {
                return connection is not null;
            }
        }
    }

    public CancellationToken ConnectionLost
    {
        get
        {
            lock (gate)
            {
                return connection?.Token ?? new CancellationToken(canceled: true);
            }
        }
    }

    internal void SetOnline(bool isOnline)
    {
        CancellationTokenSource? lost;
        lock (gate)
        {
            lost = connection;
            if (isOnline == (lost is not null))
            {
                return;
            }

            connection = isOnline ? new CancellationTokenSource() : null;
            if (connection is { } available)
            {
                online.SetResult(available.Token);
            }
            else
            {
                online = NewSignal();
            }
        }

        lost?.Cancel();
        ChangedState?.Invoke(this, EventArgs.Empty);
    }

    public async Task<T> RunWhenOnlineAsync<T>(
        Func<CancellationToken, Task<T>> operation, Action waiting, Action restored, CancellationToken cancellationToken)
    {
        var reportedWaiting = false;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Task<CancellationToken> nextConnection;
            lock (gate)
            {
                nextConnection = online.Task;
            }

            if (!nextConnection.IsCompleted && !reportedWaiting)
            {
                waiting();
                reportedWaiting = true;
            }

            var lost = await nextConnection.WaitAsync(cancellationToken);
            if (lost.IsCancellationRequested)
            {
                continue;
            }

            using var attempt = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, lost);
            try
            {
                attempt.Token.ThrowIfCancellationRequested();
                if (reportedWaiting)
                {
                    // Let short interface flaps settle before opening another remote session.
                    await Task.Delay(TimeSpan.FromMilliseconds(500), attempt.Token);
                    restored();
                    reportedWaiting = false;
                }

                var result = await operation(attempt.Token);
                attempt.Token.ThrowIfCancellationRequested();
                return result;
            }
            catch (Exception) when (lost.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
            {
                if (!reportedWaiting)
                {
                    waiting();
                    reportedWaiting = true;
                }
            }
        }
    }

    private static TaskCompletionSource<CancellationToken> NewSignal() =>
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    private static NetworkAvailability CreatePlatformMonitor()
    {
        var monitor = new NetworkAvailability(NetworkInterface.GetIsNetworkAvailable());
        NetworkChange.NetworkAvailabilityChanged += (_, args) => monitor.SetOnline(args.IsAvailable);
        monitor.SetOnline(NetworkInterface.GetIsNetworkAvailable());
        return monitor;
    }
}
