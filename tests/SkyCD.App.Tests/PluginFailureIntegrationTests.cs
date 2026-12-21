using SkyCD.TestSupport;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Plugins;
using SkyCD.SDK.Capabilities.Menu;
using SkyCD.Plugin.Host.Menu;
using Xunit;

namespace SkyCD.App.Tests;

public sealed class PluginFailureIntegrationTests
{
    [Fact]
    public async Task GuardedCommandPublishesSafeReportEvenWhenAnotherObserverFails()
    {
        PluginFailure? captured = null;
        void Capture(PluginFailure failure) => captured = failure;
        void BrokenObserver(PluginFailure _) => throw new InvalidOperationException();
        PluginFailure.Reported += BrokenObserver;
        PluginFailure.Reported += Capture;
        try
        {
            var manager = new MenuExtensionManager([new FailingMenu()]);
            var result = await manager.ExecuteAsync("fail", new TestMenuCatalog(), [], TimeSpan.FromSeconds(5));
            Assert.False(result.Success);
            Assert.DoesNotContain("private", result.Error!);
            Assert.NotNull(captured);
            Assert.Equal("menu", captured.Operation);
            Assert.Equal(64, captured.Fingerprint.Length);
        }
        finally
        {
            PluginFailure.Reported -= BrokenObserver;
            PluginFailure.Reported -= Capture;
        }
    }

    [Fact]
    public async Task CallerCancellationDoesNotProduceFailureReport()
    {
        var reported = false;
        void Capture(PluginFailure _) => reported = true;
        PluginFailure.Reported += Capture;
        try
        {
            using var cts = new CancellationTokenSource();
            cts.Cancel();
            var manager = new MenuExtensionManager([new FailingMenu()]);
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => manager.ExecuteAsync(
                "fail", new TestMenuCatalog(), [], TimeSpan.FromSeconds(5), cts.Token));
            Assert.False(reported);
        }
        finally { PluginFailure.Reported -= Capture; }
    }

    private sealed class FailingMenu : IMenuPluginCapability
    {
        public IReadOnlyCollection<IPositionedMenuItem> MenuContributions => [new TestMenuItem("fail", "Fail", "tools") { Execute = (_, _, token) => FailAsync(token) }];

        private static Task FailAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromException(new InvalidOperationException("private token=secret C:\\Users\\private"));
        }
    }
}
