using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Plugin.Host.Menu;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Capabilities.Menu;
using SkyCD.Presentation.Localization;
using SkyCD.UI.Localization;
using Xunit;

namespace SkyCD.App.Tests;

public sealed class PluginCommandNotificationTests
{
    private const string Notification = "Split Catalog needs a legacy SkyCD text (.scd) catalog.";

    [Fact]
    public async Task NotificationIssuedByTheCommandOutlivesCommandCompletion()
    {
        using var vm = MainWindowViewModel.CreateForInMemoryCatalog(TestCatalogEntries.Default(),
            menuExtensionManager: new MenuExtensionManager([new NotifyingMenu()]));

        await vm.ExecutePluginMenuCommandAsync("test.notify");

        Assert.Equal(Notification, vm.StatusText);
    }

    [Fact]
    public async Task CommandWithoutNotificationCompletesWithTheDoneStatus()
    {
        using var vm = MainWindowViewModel.CreateForInMemoryCatalog(TestCatalogEntries.Default(),
            menuExtensionManager: new MenuExtensionManager([new SilentMenu()]));

        await vm.ExecutePluginMenuCommandAsync("test.silent");

        Assert.Equal(LocalizationService.Current.Get(TextKeys.Done), vm.StatusText);
    }

    [Fact]
    public async Task MenuCommandProgressIsShownUntilTheCommandEnds()
    {
        var plugin = new ProgressMenu();
        using var vm = MainWindowViewModel.CreateForInMemoryCatalog(TestCatalogEntries.Default(),
            menuExtensionManager: new MenuExtensionManager([plugin]));

        var execution = vm.ExecutePluginMenuCommandAsync("test.progress");
        try
        {
            Assert.True(vm.IsStatusBarProgressVisible);
            Assert.Equal(42, vm.StatusBarProgressValue);
        }
        finally
        {
            plugin.Completion.SetResult();
            await execution;
        }

        Assert.False(vm.IsStatusBarProgressVisible);
        plugin.Reporter!.Report(90);
        Assert.False(vm.IsStatusBarProgressVisible);
    }

    private sealed class ProgressMenu : IMenuPluginCapability
    {
        public TaskCompletionSource Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public IProgress<int>? Reporter { get; private set; }

        public IReadOnlyCollection<MenuContribution> GetMenuContributions() =>
            [new("test.progress", "Progress", "Tools")];

        public Task ExecuteMenuCommandAsync(string commandId, MenuCommandContext context,
            CancellationToken cancellationToken = default)
        {
            Reporter = context.Progress;
            Reporter!.Report(42);
            return Completion.Task;
        }
    }

    private sealed class NotifyingMenu : IMenuPluginCapability
    {
        public IReadOnlyCollection<MenuContribution> GetMenuContributions() =>
            [new("test.notify", "Notify", "Tools")];

        public async Task ExecuteMenuCommandAsync(string commandId, MenuCommandContext context,
            CancellationToken cancellationToken = default) =>
            await context.HostApi!.NotifyAsync(Notification, cancellationToken);
    }

    private sealed class SilentMenu : IMenuPluginCapability
    {
        public IReadOnlyCollection<MenuContribution> GetMenuContributions() =>
            [new("test.silent", "Silent", "Tools")];

        public Task ExecuteMenuCommandAsync(string commandId, MenuCommandContext context,
            CancellationToken cancellationToken = default) => Task.CompletedTask;
    }
}
