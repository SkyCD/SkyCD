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
    public async Task ExecuteAsync_StartsTheTimeoutAfterConfirmation()
    {
        var confirmation = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var menu = new HealthyMenu(completion.Task, requiresConfirmation: true);
        var manager = new MenuExtensionManager([menu]);

        try
        {
            var execution = manager.ExecuteAsync("healthy", new MenuCommandContext(), TimeSpan.FromMilliseconds(20),
                confirm: (_, _) => confirmation.Task);
            await Task.Delay(TimeSpan.FromMilliseconds(100));

            Assert.False(execution.IsCompleted);
            Assert.False(menu.Executed);
            confirmation.SetResult(true);

            var result = await execution.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.True(menu.Executed);
            Assert.True(menu.ConfirmationGranted);
            Assert.True(result.TimedOut);
        }
        finally
        {
            confirmation.TrySetResult(false);
            completion.TrySetResult();
        }
    }

    [Fact]
    public async Task ExecuteAsync_DoesNotRunACommandWhenConfirmationIsDeclined()
    {
        var menu = new HealthyMenu(requiresConfirmation: true);
        var manager = new MenuExtensionManager([menu]);

        await manager.ExecuteAsync("healthy", new MenuCommandContext(), TimeSpan.FromSeconds(1),
            confirm: (_, _) => Task.FromResult(false));

        Assert.False(menu.Executed);
    }

    private sealed class RecordingMenu(IReadOnlyCollection<MenuContribution> commands) : IMenuPluginCapability
    {
        public string? ExecutedId { get; private set; }

        public IReadOnlyCollection<MenuContribution> GetMenuContributions() => commands;

        public Task ExecuteMenuCommandAsync(string commandId, MenuCommandContext context,
            CancellationToken cancellationToken = default)
        {
            ExecutedId = commandId;
            return Task.CompletedTask;
        }
    }

    private sealed class ThrowingMenu : IMenuPluginCapability
    {
        public IReadOnlyCollection<MenuContribution> GetMenuContributions() =>
            throw new MissingMethodException("Simulates a plugin built against an older SDK contract.");

        public Task ExecuteMenuCommandAsync(string commandId, MenuCommandContext context,
            CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class HealthyMenu(Task? execution = null, bool requiresConfirmation = false) : IMenuPluginCapability
    {
        public bool Executed { get; private set; }
        public bool ConfirmationGranted { get; private set; }

        public IReadOnlyCollection<MenuContribution> GetMenuContributions() =>
            [new("healthy", "Healthy", "Tools", 5)];

        public MenuCommandConfirmation? GetMenuConfirmation(string commandId, MenuCommandContext context) =>
            requiresConfirmation ? new MenuCommandConfirmation("Confirm", "Continue?") : null;

        public Task ExecuteMenuCommandAsync(string commandId, MenuCommandContext context,
            CancellationToken cancellationToken = default)
        {
            Executed = true;
            ConfirmationGranted = context.ConfirmationGranted;
            return execution ?? Task.CompletedTask;
        }
    }
}
