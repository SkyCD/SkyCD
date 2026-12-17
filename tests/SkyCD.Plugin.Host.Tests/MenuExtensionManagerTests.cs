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
            lock (failures)
            {
                Assert.Contains(failures, failure => failure.Operation == "menu");
            }
        }
        finally
        {
            PluginFailure.Reported -= Capture;
        }
    }

    [Fact]
    public async Task MenuCommands_HaveOneOwnerAcrossLocations()
    {
        var organizer = new RecordingMenu(
        [
            new("organize.open", "Open", "Tools", 1),
            new("organize.sort", "Sort", "Tools", 2),
            new("organize.sort", "Sort", "Catalog", 1)
        ]);
        var browser = new RecordingMenu(
        [
            new("Organize.Open", "Open", "Help", 1),
            new("browse.back", "Back", "Help", 2)
        ]);
        var manager = new MenuExtensionManager([organizer, browser]);

        var sort = Assert.Single(manager.GetMenuContributions("Tools"));
        Assert.Equal("organize.sort", sort.CommandId);
        Assert.Equal(sort.CommandId, Assert.Single(manager.GetMenuContributions("Catalog")).CommandId);
        Assert.Equal("browse.back", Assert.Single(manager.GetMenuContributions("Help")).CommandId);
        Assert.Null(manager.GetCommandOwner("organize.open"));

        var result = await manager.ExecuteAsync(sort.CommandId.ToUpperInvariant(),
            new MenuCommandContext(), Timeout.InfiniteTimeSpan);

        Assert.True(result.Success);
        Assert.Equal(sort.CommandId, organizer.ExecutedId);
        Assert.Null(browser.ExecutedId);
    }

    [Fact]
    public void ContextMenuContributions_ShareOwnershipWithMainMenuAcrossCapabilities()
    {
        var organizer = new RecordingMenu(
            [new("organize.open", "Open", "Tools", 1)],
            [new("organize.open", "Open", 1)]);
        var browser = new RecordingMenu(
            [],
            [
                new("organize.open", "Open elsewhere", 1),
                new("browse.back", "Back", 2, "Navigation")
            ]);
        var manager = new MenuExtensionManager([organizer, browser]);

        Assert.Empty(manager.GetMenuContributions("Tools"));
        var back = Assert.Single(manager.GetContextMenuContributions());
        Assert.Equal("browse.back", back.CommandId);
        Assert.Null(manager.GetCommandOwner("organize.open"));
        Assert.Null(manager.GetContextMenuContribution("organize.open"));
    }

    [Fact]
    public async Task ContextMenuContribution_ExecutesThroughItsOwner()
    {
        var organizer = new RecordingMenu(
            [],
            [new("organize.locate", "Open in Locations", 1, "Locations")]);
        var manager = new MenuExtensionManager([organizer]);

        var contribution = Assert.Single(manager.GetContextMenuContributions());
        Assert.Equal("Locations", contribution.Submenu);
        Assert.Equal(contribution.CommandId, manager.GetContextMenuContribution("ORGANIZE.LOCATE")?.CommandId);
        Assert.Null(manager.GetCommandContribution(contribution.CommandId));

        var result = await manager.ExecuteAsync("ORGANIZE.LOCATE", new MenuCommandContext(),
            Timeout.InfiniteTimeSpan);

        Assert.True(result.Success);
        Assert.Equal("organize.locate", organizer.ExecutedId);
    }

    [Fact]
    public void ContextMenuContribution_AvailabilityCallbackFaultIsIsolated()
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
            var contribution = new ContextMenuContribution("faulty.context", "Faulty", 1)
            {
                CanExecute = _ => throw new InvalidOperationException("boom")
            };
            var manager = new MenuExtensionManager([new RecordingMenu([], [contribution])]);

            Assert.False(manager.CanExecute(contribution, new MenuCommandAvailabilityContext([], true)));
            lock (failures)
            {
                Assert.Contains(failures, failure => failure.Operation == "menu");
            }
        }
        finally
        {
            PluginFailure.Reported -= Capture;
        }
    }

    [Fact]
    public void Constructor_SkipsContextContributionsThatThrow()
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
            var manager = new MenuExtensionManager([new ThrowingContextMenu(), new HealthyMenu()]);

            Assert.Contains(manager.GetMenuContributions("Tools"), contribution => contribution.CommandId == "healthy");
            lock (failures)
            {
                Assert.Contains(failures,
                    failure => failure.Operation == "menu" && failure.ExceptionType == nameof(InvalidOperationException));
            }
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

    [Fact]
    public async Task ExecuteAsync_OnlyCountsTimeWhileTheOwnerCanAcceptInput()
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var manager = new MenuExtensionManager([new HealthyMenu(completion.Task)]);
        var blocked = 1;
        var execution = manager.ExecuteAsync("healthy", new MenuCommandContext(), TimeSpan.FromMilliseconds(20),
            isTimeoutSuspended: () => Volatile.Read(ref blocked) == 1);

        try
        {
            await Task.Delay(TimeSpan.FromMilliseconds(150));
            Assert.False(execution.IsCompleted);

            Volatile.Write(ref blocked, 0);
            var result = await execution.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.True(result.TimedOut);
        }
        finally
        {
            completion.TrySetResult();
        }
    }

    [Fact]
    public async Task ExecuteAsync_CanBeCanceledWhileTheOwnerIsBlocked()
    {
        using var cancellation = new CancellationTokenSource();
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var manager = new MenuExtensionManager([new HealthyMenu(completion.Task)]);
        var execution = manager.ExecuteAsync("healthy", new MenuCommandContext(), TimeSpan.FromMilliseconds(20),
            cancellation.Token, isTimeoutSuspended: () => true);

        try
        {
            cancellation.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => execution.WaitAsync(TimeSpan.FromSeconds(5)));
        }
        finally
        {
            completion.TrySetResult();
        }
    }

    private sealed class RecordingMenu(
        IReadOnlyCollection<MenuContribution> commands,
        IReadOnlyCollection<ContextMenuContribution>? context = null) : IMenuPluginCapability
    {
        public string? ExecutedId { get; private set; }

        public IReadOnlyCollection<MenuContribution> GetMenuContributions() => commands;

        public IReadOnlyCollection<ContextMenuContribution> GetContextMenuContributions() => context ?? [];

        public Task ExecuteMenuCommandAsync(string commandId, MenuCommandContext context,
            CancellationToken cancellationToken = default)
        {
            ExecutedId = commandId;
            return Task.CompletedTask;
        }
    }

    private sealed class ThrowingContextMenu : IMenuPluginCapability
    {
        public IReadOnlyCollection<MenuContribution> GetMenuContributions() => [];

        public IReadOnlyCollection<ContextMenuContribution> GetContextMenuContributions() =>
            throw new InvalidOperationException("context boom");

        public Task ExecuteMenuCommandAsync(string commandId, MenuCommandContext context,
            CancellationToken cancellationToken = default) => Task.CompletedTask;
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
