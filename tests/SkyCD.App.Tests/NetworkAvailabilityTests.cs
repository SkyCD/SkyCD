using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.App.Connectivity;
using SkyCD.SDK.Networking;
using Xunit;

namespace SkyCD.App.Tests;

public sealed class NetworkAvailabilityTests
{
    [Fact]
    public void SdkServiceRaisesChangedStateOnlyForConnectivityTransitions()
    {
        var network = new NetworkAvailability(isOnline: false);
        INetworkAvailability service = network;
        var states = new List<bool>();
        service.ChangedState += (sender, args) =>
        {
            Assert.Same(service, sender);
            Assert.Same(EventArgs.Empty, args);
            states.Add(service.IsOnline);
        };

        network.SetOnline(false);
        network.SetOnline(true);
        network.SetOnline(true);
        network.SetOnline(false);

        Assert.Equal(new[] { true, false }, states);
    }

    [Fact]
    public async Task CancelingWhileOfflineDoesNotStartTheOperationAfterRecovery()
    {
        var network = new NetworkAvailability(isOnline: false);
        using var cancellation = new CancellationTokenSource();
        var operation = network.RunWhenOnlineAsync<int>(
            _ => throw new InvalidOperationException("The operation must not start."),
            () => { },
            () => throw new InvalidOperationException("Recovery must not be reported."),
            cancellation.Token);

        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => operation.WaitAsync(TimeSpan.FromSeconds(10)));
        network.SetOnline(true);
    }

    [Fact]
    public async Task ServiceFailureWithAnAvailableConnectionDoesNotWaitForRecovery()
    {
        var network = new NetworkAvailability(isOnline: true);
        var attempts = 0;
        var operation = network.RunWhenOnlineAsync(_ =>
        {
            attempts++;
            return Task.FromException<int>(new IOException("Server unavailable."));
        }, () => throw new InvalidOperationException("No disconnect was observed."), () => { }, CancellationToken.None);

        await Assert.ThrowsAsync<IOException>(() => operation.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.Equal(1, attempts);
    }
}
