using SkyCD.Presentation.UserInterfaceCommands.View;
using SkyCD.TestSupport;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using CommunityToolkit.Mvvm.Input;
using SkyCD.Documents;
using SkyCD.Documents.Enum;
using SkyCD.Plugin.Host.Catalog;
using SkyCD.Presentation.ViewModels;

using SkyCD.SDK.UI;
using SkyCD.SDK.UI.Menu;
using SkyCD.Plugin.Host.Menu;
using SkyCD.SDK.UI.Toolbars;
using SkyCD.SDK.Plugins;
using SkyCD.UI.Controls.Toolbars;
using Xunit;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.Database.Catalog.Items;

namespace SkyCD.App.Tests;

public sealed class PluginToolbarTests
{
    [Fact]
    public void OptionsSave_PersistsEditsToBothToolbarsAfterSwitching()
    {
        using var vm = MainWindowViewModel.CreateForInMemoryCatalog(TestCatalogEntries.Default());
        var dialog = new OptionsDialogViewModel(["English"]);
        dialog.SetToolbarCustomization(vm.CreateToolbarCustomizationTargets(), vm.ActiveToolbarId);
        Assert.True(dialog.ShowToolbarSelector);

        var feature = new TestFeature();
        vm.RefreshPluginMenuServices(new MenuExtensionManager([feature]));
        vm.RefreshCatalogFeatureServices(new CatalogFeatureExtensionManager([feature]));
        var toolbarMenu = Assert.Single(vm.ViewMenuItems, item => item.Key == "view_toolbars");
        toolbarMenu.Items[1].Command!.Execute(null);
        dialog.SetToolbarCustomization(vm.CreateToolbarCustomizationTargets(), vm.ActiveToolbarId);
        dialog.ToolbarLayoutApplied += (_, args) => vm.ApplyToolbarLayouts(args.Layouts);

        Assert.True(dialog.ShowToolbarSelector);
        var plugin = Assert.IsType<ToolbarCustomizationTarget>(dialog.SelectedToolbarTarget);
        Assert.Equal(TestFeature.ToolbarId, plugin.Id);
        plugin.Editor.ReplaceConfiguredButtons([]);

        var file = Assert.Single(dialog.ToolbarTargets, target => target.Id == MainWindowViewModel.FileToolbarId);
        dialog.SelectedToolbarTarget = file;
        Assert.Same(file.Editor, dialog.Toolbar);
        var refresh = file.Editor.AvailableButtons.Single(item => item.Id == RefreshCatalogCommand.Id);
        file.Editor.ReplaceConfiguredButtons([.. file.Editor.ConfiguredButtons, refresh]);

        dialog.SelectedToolbarTarget = plugin;
        Assert.Empty(dialog.Toolbar!.ConfiguredButtons);
        var editor = dialog.Toolbar;
        var command = Assert.Single(editor.AvailableButtons);
        editor.ReplaceConfiguredButtons([ToolbarConfiguratorItem.Separator("Separator"), command]);
        Assert.True(editor.ConfiguredButtons[0].IsSeparator);
        editor.Reset();
        Assert.Equal(TestFeature.CommandId, Assert.Single(editor.ConfiguredButtons).Id);
        editor.ReplaceConfiguredButtons([]);
        Assert.NotEmpty(vm.GetToolbarEntries(TestFeature.ToolbarId));
        dialog.ConfirmCommand.Execute(null);

        var saved = new AppOptionsDocument();
        vm.SaveToolbarSettings(saved);
        Assert.Equal(TestFeature.ToolbarId, saved.ActiveToolbarId);
        Assert.NotNull(saved.Toolbar);
        Assert.Contains(saved.Toolbar, item => item.CommandId == RefreshCatalogCommand.Id);
        var savedPlugin = Assert.Single(saved.PluginToolbarLayouts);
        Assert.Equal(TestFeature.ToolbarId, savedPlugin.ToolbarId);
        Assert.Empty(savedPlugin.Items);
    }

    [Fact]
    public async Task IndependentToolbarsRestoreVisibilityPlacementAndSelectionAwareCommands()
    {
        var plugin = new TestFeature();
        using var vm = MainWindowViewModel.CreateForInMemoryCatalog(
        [
            new CatalogDocument { Id = "folder", Name = "Folder", Type = CatalogDocumentType.Folder },
            new CatalogDocument { Id = "disc", Name = "Disc", Type = CatalogDocumentType.Media, ParentId = "folder" },
            new CatalogDocument { Id = "file", Name = "File", Type = CatalogDocumentType.File, ParentId = "folder" }
        ]);
        vm.SelectedTreeNode = Assert.Single(vm.TreeNodes, node => node.Key == "folder");
        vm.RefreshPluginMenuServices(new MenuExtensionManager([plugin]));
        vm.RefreshCatalogFeatureServices(new CatalogFeatureExtensionManager([plugin]));

        var toolbarMenu = Assert.Single(vm.ViewMenuItems, item => item.Key == "view_toolbars");
        Assert.All(toolbarMenu.Items, item => Assert.Equal(MenuItemToggleType.CheckBox, item.ToggleType));
        Assert.Same(toolbarMenu.Items[0], Assert.Single(toolbarMenu.Items, item => item.IsChecked));

        toolbarMenu.Items[1].Command!.Execute(null);
        Assert.All(toolbarMenu.Items, item => Assert.Equal(MenuItemToggleType.CheckBox, item.ToggleType));
        Assert.All(toolbarMenu.Items, item => Assert.True(item.IsChecked));
        Assert.Equal(TestFeature.CommandId, Assert.Single(vm.ToolbarEntries).CommandId);

        var button = Assert.Single(vm.ToolbarCommands(trackSelection: true));
        Assert.Equal("Action", button.Button.Title);
        Assert.Equal("Run the media action from the toolbar", button.Button.Description);
        var command = button.Command!;
        var changes = 0;
        command.CanExecuteChanged += (_, _) => changes++;
        var disc = Assert.Single(vm.BrowserItems, item => item.Id == "disc");
        var file = Assert.Single(vm.BrowserItems, item => item.Id == "file");

        vm.SelectedBrowserItems = new List<CatalogDocument> { disc };
        Assert.True(command.CanExecute(null));
        Assert.True(changes > 0);
        var contextCommand = Assert.Single(vm.BrowserContextMenuItems, item => item.Key == TestFeature.CommandId);
        Assert.True(contextCommand.IsEnabled);
        Assert.Equal("Run the media action on the selected item", contextCommand.Description);

        vm.SelectedBrowserItems = new List<CatalogDocument> { disc, file };
        Assert.False(command.CanExecute(null));
        Assert.False(Assert.Single(vm.BrowserContextMenuItems, item => item.Key == TestFeature.CommandId).IsEnabled);
        await Assert.IsAssignableFrom<IAsyncRelayCommand>(command).ExecuteAsync(null);
        Assert.Equal(0, plugin.Executions);

        vm.SelectedBrowserItems = new List<CatalogDocument> { disc };
        await Assert.IsAssignableFrom<IAsyncRelayCommand>(command).ExecuteAsync(null);
        Assert.Equal(1, plugin.Executions);

        vm.ApplyToolbarLayout([]);
        vm.MoveToolbar(TestFeature.ToolbarId, bottom: true, beforeId: null, row: 1, offset: 75);
        var options = new AppOptionsDocument();
        vm.SaveToolbarSettings(options);
        toolbarMenu.Items[0].Command!.Execute(null);
        Assert.Same(toolbarMenu.Items[1], Assert.Single(toolbarMenu.Items, item => item.IsChecked));
        toolbarMenu.Items[1].Command!.Execute(null);
        Assert.All(toolbarMenu.Items, item => Assert.False(item.IsChecked));

        vm.LoadToolbarLayout(options.Toolbar, options.ActiveToolbarId, options.PluginToolbarLayouts,
            options.VisibleToolbarIds, options.TopToolbarIds, options.BottomToolbarIds, options.ToolbarPositions);
        var position = Assert.IsType<ToolbarPositionDocument>(vm.GetToolbarPosition(TestFeature.ToolbarId));
        Assert.Equal((1, 75d), (position.Row, position.Offset));
        Assert.Equal(TestFeature.ToolbarId, vm.ActiveToolbarId);
        Assert.Empty(vm.ToolbarEntries);
        Assert.All(toolbarMenu.Items, item => Assert.True(item.IsChecked));
        Assert.Equal(MainWindowViewModel.FileToolbarId, Assert.Single(vm.GetDockedToolbarIds(bottom: false)));
        Assert.Equal(TestFeature.ToolbarId, Assert.Single(vm.GetDockedToolbarIds(bottom: true)));

        vm.MoveToolbar(TestFeature.ToolbarId, bottom: false, beforeId: MainWindowViewModel.FileToolbarId);
        Assert.Equal([TestFeature.ToolbarId, MainWindowViewModel.FileToolbarId], vm.GetDockedToolbarIds(bottom: false));
        Assert.Empty(vm.GetDockedToolbarIds(bottom: true));
    }

    [Fact]
    public void ThrowingApplicabilityDisablesCommandDuringSelectionRefreshAndContextMenuRebuild()
    {
        var exception = new InvalidOperationException("Applicability failed");
        var failing = new TestFeature
        {
            ContextMenuContributions =
            [
                new TestMenuItem(TestFeature.CommandId, "Test action", Order: 0)
                {
                    Enabled = (_, selection) => Task.FromResult(selection.All(entry => entry.Kind == CatalogItemKind.File ? throw exception : true))
                },
                new TestMenuItem("test.healthy", "Healthy action", Order: 1)
            ]
        };
        using var vm = MainWindowViewModel.CreateForInMemoryCatalog(
        [
            new CatalogDocument { Id = "folder", Name = "Folder", Type = CatalogDocumentType.Folder },
            new CatalogDocument { Id = "disc", Name = "Disc", Type = CatalogDocumentType.Media, ParentId = "folder" },
            new CatalogDocument { Id = "file", Name = "File", Type = CatalogDocumentType.File, ParentId = "folder" }
        ]);
        vm.SelectedTreeNode = Assert.Single(vm.TreeNodes, node => node.Key == "folder");
        vm.RefreshPluginMenuServices(new MenuExtensionManager([failing]));
        vm.RefreshCatalogFeatureServices(new CatalogFeatureExtensionManager([failing]));
        vm.SelectedBrowserItems = new List<CatalogDocument> { Assert.Single(vm.BrowserItems, item => item.Id == "disc") };
        var previousItem = Assert.Single(vm.BrowserContextMenuItems, item => item.Key == TestFeature.CommandId);
        Assert.True(previousItem.IsEnabled);

        var failures = new List<PluginFailure>();
        PluginFailure.Reported += failures.Add;
        try
        {
            vm.SelectedBrowserItems = new List<CatalogDocument> { Assert.Single(vm.BrowserItems, item => item.Id == "file") };
        }
        finally
        {
            PluginFailure.Reported -= failures.Add;
        }

        Assert.False(previousItem.IsEnabled);
        var rebuiltItem = Assert.Single(vm.BrowserContextMenuItems, item => item.Key == TestFeature.CommandId);
        Assert.NotSame(previousItem, rebuiltItem);
        Assert.False(rebuiltItem.IsEnabled);
        Assert.True(Assert.Single(vm.BrowserContextMenuItems, item => item.Key == "test.healthy").IsEnabled);
        var expected = PluginFailure.Create(typeof(TestFeature), "menu", exception);
        Assert.Contains(failures, failure => failure.Fingerprint == expected.Fingerprint);
    }

    [Fact]
    public async Task SharedPluginCommand_KeepsToolbarButtonWhenMenuItemIsHidden()
    {
        using var vm = MainWindowViewModel.CreateForInMemoryCatalog(TestCatalogEntries.Default());
        var plugin = new SharedUiFeature();
        vm.RefreshPluginMenuServices(new MenuExtensionManager([plugin]));
        vm.RefreshCatalogFeatureServices(new CatalogFeatureExtensionManager([plugin]));
        var toolbar = Assert.Single(vm.GetToolbarCommands("shared", trackSelection: true));
        var menu = Assert.Single(vm.FileMenuItems, item => item.Key == $"file_plugin_{toolbar.Button.CommandId}");
        var command = Assert.IsAssignableFrom<IAsyncRelayCommand>(toolbar.Command);

        var menuOnly = Assert.Single(vm.FileMenuItems, item => item.Key == "file_plugin_menu-only");
        Assert.Same(toolbar.Button.Icon, menuOnly.Icon);

        Assert.Null(menu.Icon);
        Assert.NotEmpty(Assert.IsType<byte[]>(toolbar.Button.Icon));
        Assert.True(menu.IsVisible);
        Assert.True(menu.IsEnabled);
        Assert.True(command.CanExecute(null));

        Assert.True(toolbar.IsToggle);
        Assert.False(toolbar.IsChecked);
        Assert.False(menu.IsChecked);

        plugin.Enabled = false;
        plugin.IsActivated = true;
        vm.RefreshTopMenuState();
        Assert.True(menu.IsVisible);
        Assert.False(menu.IsEnabled);
        Assert.False(command.CanExecute(null));
        Assert.True(menu.IsChecked);
        Assert.True(toolbar.IsChecked);
        Assert.Same(ToolbarOnlyFeature.Artwork, toolbar.Button.Icon);
        await command.ExecuteAsync(null);
        Assert.Equal(0, plugin.Executions);

        plugin.Enabled = true;
        plugin.Visible = false;
        vm.RefreshTopMenuState();
        Assert.False(menu.IsVisible);
        Assert.False(menu.IsEnabled);
        Assert.Equal(toolbar.Button.CommandId, Assert.Single(vm.GetToolbarEntries("shared")).CommandId);
        Assert.Same(ToolbarOnlyFeature.Artwork, toolbar.Button.Icon);
        Assert.True(command.CanExecute(null));
        await command.ExecuteAsync(null);
        Assert.Equal(1, plugin.Executions);

        plugin.Visible = true;
        vm.RefreshTopMenuState();
        Assert.True(menu.IsVisible);
        Assert.True(menu.IsEnabled);
        Assert.True(command.CanExecute(null));
    }

    [Fact]
    public void PluginToolbar_UsesEncodedArtworkWithoutMenuRegistration()
    {
        using var vm = MainWindowViewModel.CreateForInMemoryCatalog(TestCatalogEntries.Default());
        var plugin = new ToolbarOnlyFeature();
        vm.RefreshCatalogFeatureServices(new CatalogFeatureExtensionManager([plugin]));

        var command = Assert.Single(vm.GetToolbarCommands(TestFeature.ToolbarId));

        Assert.Equal(ToolbarOnlyFeature.Artwork, command.Button.Icon);
        Assert.DoesNotContain(vm.BrowserContextMenuItems, item => item.Key == TestFeature.CommandId);
    }

    [Fact]
    public async Task ToolbarOnlyCommand_EvaluatesAsyncAvailabilityAndRechecksBeforeExecution()
    {
        using var vm = MainWindowViewModel.CreateForInMemoryCatalog(TestCatalogEntries.Default());
        var availability = new TaskCompletionSource<bool>();
        var executions = 0;
        var plugin = new ToolbarOnlyFeature
        {
            Enabled = (_, _) => availability.Task,
            Execute = (_, _, _) => { executions++; return Task.CompletedTask; }
        };
        vm.RefreshCatalogFeatureServices(new CatalogFeatureExtensionManager([plugin]));

        var command = Assert.IsAssignableFrom<IAsyncRelayCommand>(
            Assert.Single(vm.GetToolbarCommands(TestFeature.ToolbarId, trackSelection: true)).Command);
        Assert.False(command.CanExecute(null));
        var enabled = new TaskCompletionSource();
        command.CanExecuteChanged += (_, _) => { if (command.CanExecute(null)) enabled.TrySetResult(); };
        availability.SetResult(true);
        await enabled.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(command.CanExecute(null));

        availability = new TaskCompletionSource<bool>();
        var execution = command.ExecuteAsync(null);
        availability.SetResult(false);
        await execution;
        Assert.Equal(0, executions);

        availability = new TaskCompletionSource<bool>();
        execution = command.ExecuteAsync(null);
        availability.SetResult(true);
        await execution;
        Assert.Equal(1, executions);
    }

    private sealed class TestFeature : IToolbarCapability, IMenuPluginCapability
    {
        public const string ToolbarId = "test.toolbar";
        public const string CommandId = "test.command";

        public int Executions { get; private set; }


        public IReadOnlyCollection<IPositionedMenuItem> MenuContributions => [];

        private IReadOnlyCollection<TestMenuItem> contextItems =
        [
            new TestMenuItem(CommandId, "Test action", Order: 0)
            {
                Enabled = (_, selection) => Task.FromResult(selection.Count > 0 && selection.All(entry => entry.Kind == CatalogItemKind.Media)),
                Description = "Run the media action on the selected item"
            }
        ];

        public IReadOnlyCollection<IPositionedMenuItem> ContextMenuContributions
        {
            get => contextItems.Select(item => item with { Execute = (_, _, _) => { Executions++; return Task.CompletedTask; } }).ToArray();
            init => contextItems = value.Cast<TestMenuItem>().ToArray();
        }

        public IReadOnlyList<IToolbar> Toolbars =>
        [
            new TestToolbar(ToolbarId, "Test toolbar", 0,
            [
                new TestToolbarButton(CommandId, "Action")
                {
                    Description = "Run the media action from the toolbar",
                    Icon = ToolbarOnlyFeature.Artwork,
                    Enabled = (_, selection) => Task.FromResult(selection.Count > 0 && selection.All(entry => entry.Kind == CatalogItemKind.Media)),
                    Execute = (_, _, _) => { Executions++; return Task.CompletedTask; }
                },
                new TestToolbarButton("iconless", "Missing icon")
            ])
        ];
    }

    private sealed class SharedUiFeature : IUserInterfaceCommand, IToggleableMenuItem, IMenuPluginCapability, IToolbarCapability
    {
        public string CommandId => "shared-command";
        public bool Enabled { get; set; } = true;
        public int Executions { get; private set; }
        public bool IsActivated { get; set; }
        public string Location => "File";
        public IReadOnlyCollection<IPositionedMenuItem> MenuContributions =>
        [
            this,
            new TestMenuItem("menu-only", "Menu only", "File") { Icon = ToolbarOnlyFeature.Artwork }
        ];
        public string Title => "Shared command";
        public byte[] Icon => ToolbarOnlyFeature.Artwork;
        public IReadOnlyList<IToolbar> Toolbars => [new TestToolbar("shared", "Shared", 0, [this])];
        public bool Visible { get; set; } = true;

        public Task ExecuteAsync(ICatalog activeCatalog, IReadOnlyCollection<CatalogItem> selectedCatalogItems,
            CancellationToken cancellationToken)
        {
            Executions++;
            return Task.CompletedTask;
        }

        public Task<bool> IsEnabledAsync(ICatalog activeCatalog, IReadOnlyCollection<CatalogItem> selectedCatalogItems) =>
            Task.FromResult(Enabled);

        public Task<bool> IsVisibleAsync(ICatalog activeCatalog, IReadOnlyCollection<CatalogItem> selectedCatalogItems) =>
            Task.FromResult(Visible);
    }

    private sealed class ToolbarOnlyFeature : IToolbarCapability
    {
        public static byte[] Artwork { get; } = "<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 16 16\"><circle cx=\"8\" cy=\"8\" r=\"6\"/></svg>"u8.ToArray();
        public Func<ICatalog, IReadOnlyCollection<CatalogItem>, Task<bool>>? Enabled { get; init; }
        public Func<ICatalog, IReadOnlyCollection<CatalogItem>, CancellationToken, Task>? Execute { get; init; }
        public IReadOnlyList<IToolbar> Toolbars =>
            [new TestToolbar(TestFeature.ToolbarId, "Toolbar", 0,
                [new TestToolbarButton(TestFeature.CommandId, "Action") { Icon = Artwork, Enabled = Enabled, Execute = Execute }])];
    }
}
