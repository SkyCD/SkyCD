using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Plugins;
using SkyCD.SDK.Capabilities.Menu;
using SkyCD.Plugin.Host.Menu;
using Xunit;

namespace SkyCD.Plugin.Host.Tests;

public class MenuExtensionManagerTests
{
    [Fact]
    public void LegacyFourArgumentOverload_ExistsForPluginsBuiltAgainstOlderContract()
    {
        var overload = typeof(MenuContribution).GetConstructor(
            [typeof(string), typeof(string), typeof(string), typeof(int)]);

        Assert.NotNull(overload);
        var contribution = (MenuContribution)overload.Invoke(["demo.legacy", "Legacy", "Tools", 10]);
        Assert.Equal("demo.legacy", contribution.CommandId);
        Assert.Equal(10, contribution.Order);
        Assert.False(contribution.RequiresLocalFile);
    }

    [Fact]
    public void Constructor_SkipsCapabilityWhoseContributionsThrow()
    {
        var failures = new List<PluginFailure>();
        void Capture(PluginFailure failure)
        {
            lock (failures)
            {
                failures.Add(failure);
            }
        }

        PluginFailure.Reported += Capture;
        try
        {
            var manager = new MenuExtensionManager([new ThrowingMenu(), new HealthyMenu()]);

            var contributions = manager.GetMenuContributions("Tools");

            var single = Assert.Single(contributions);
            Assert.Equal("healthy", single.CommandId);
            // Other plugin types in this assembly publish to the same static event in parallel.
            Assert.Contains(failures, failure => failure.Operation == "menu");
        }
        finally
        {
            PluginFailure.Reported -= Capture;
        }
    }

    [Fact]
    public async Task ExecuteAsync_ReportsTimeoutWhilePluginTaskIsStillPending()
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var manager = new MenuExtensionManager([new HealthyMenu(completion.Task)]);

        try
        {
            var result = await manager.ExecuteAsync("healthy", new MenuCommandContext(), TimeSpan.FromMilliseconds(20))
                .WaitAsync(TimeSpan.FromSeconds(5));

            Assert.False(completion.Task.IsCompleted);
            Assert.False(result.Success);
            Assert.True(result.TimedOut);
        }
        finally
        {
            completion.TrySetResult();
        }
    }

    [Fact]
    public async Task ExecuteAsync_PropagatesCallerCancellationWhilePluginTaskIsStillPending()
    {
        using var cancellation = new CancellationTokenSource();
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var manager = new MenuExtensionManager([new HealthyMenu(completion.Task)]);

        try
        {
            var execution = manager.ExecuteAsync("healthy", new MenuCommandContext(), Timeout.InfiniteTimeSpan,
                cancellation.Token);
            cancellation.Cancel();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => execution.WaitAsync(TimeSpan.FromSeconds(5)));
            Assert.False(completion.Task.IsCompleted);
        }
        finally
        {
            completion.TrySetResult();
        }
    }

    private sealed class ThrowingMenu : IMenuPluginCapability
    {
        public IReadOnlyCollection<MenuContribution> GetMenuContributions() =>
            throw new MissingMethodException("Simulates a plugin built against an older SDK contract.");

        public Task ExecuteMenuCommandAsync(string commandId, MenuCommandContext context,
            CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class HealthyMenu(Task? execution = null) : IMenuPluginCapability
    {
        public IReadOnlyCollection<MenuContribution> GetMenuContributions() =>
            [new("healthy", "Healthy", "Tools", 5)];

        public Task ExecuteMenuCommandAsync(string commandId, MenuCommandContext context,
            CancellationToken cancellationToken = default) => execution ?? Task.CompletedTask;
    }
}
