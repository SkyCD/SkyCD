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
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.SDK.Capabilities.Menu;
using SkyCD.Plugin.Host.Menu;
using SkyCD.SDK.Capabilities.Toolbars;
using SkyCD.SDK.Plugins;
using SkyCD.UI.Controls.Toolbars;
using Xunit;
using SkyCD.SDK.Models;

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
        var refresh = file.Editor.AvailableButtons.Single(item => item.Id == ToolbarCommandIds.Refresh);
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
        Assert.Contains(saved.Toolbar, item => item.CommandId == ToolbarCommandIds.Refresh);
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
        Assert.Equal("Action", button.Label);
        Assert.Equal("Run the media action from the toolbar", button.Description);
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
        await vm.ExecutePluginMenuCommandAsync(TestFeature.CommandId, fromContextMenu: true);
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
                new(TestFeature.CommandId, "Test action", Order: 0)
                {
                    CanExecute = context => context.Selection.All(entry => entry.Kind == CatalogItemKind.File ? throw exception : true)
                },
                new("test.healthy", "Healthy action", Order: 1) { CanExecute = _ => true }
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
    public void PluginToolbar_LegacyAssetIconReferenceIsMigratedOnLoad()
    {
        using var vm = MainWindowViewModel.CreateForInMemoryCatalog(TestCatalogEntries.Default());
        var plugin = new TestFeature { IconKey = "/Assets/new.png" };
        vm.RefreshPluginMenuServices(new MenuExtensionManager([plugin]));
        vm.RefreshCatalogFeatureServices(new CatalogFeatureExtensionManager([plugin]));

        var command = Assert.Single(vm.GetToolbarCommands(TestFeature.ToolbarId));

        Assert.Equal(ToolbarIconKeys.NewCatalog, command.IconPath);
    }

    private sealed class TestFeature : ICatalogFeaturePluginCapability, IMenuPluginCapability
    {
        public const string ToolbarId = "test.toolbar";
        public const string CommandId = "test.command";

        public string IconKey { get; init; } = ToolbarIconKeys.Properties;

        public int Executions { get; private set; }

        public event EventHandler? DataChanged
        {
            add { }
            remove { }
        }

        public IReadOnlyList<EntryDecoration> GetEntryDecorations(IReadOnlyList<CatalogItem> entries) => [];

        public IReadOnlyList<DetailsColumnContribution> DetailsColumns => [];

        public IReadOnlyList<AdvancedSearchFieldContribution> AdvancedSearchFields => [];

        public IReadOnlyCollection<MenuContribution> MenuContributions => [];

        public IReadOnlyCollection<MenuContribution> ContextMenuContributions { get; init; } =
        [
            new(CommandId, "Test action", Order: 0)
            {
                CanExecute = context => context.Selection.Count > 0 && context.Selection.All(entry => entry.Kind == CatalogItemKind.Media),
                Description = "Run the media action on the selected item"
            }
        ];

        public IReadOnlyList<ToolbarContribution> Toolbars =>
        [
            new(ToolbarId, "Test toolbar", 0,
            [
                new(CommandId, IconKey) { Label = "Action", Description = "Run the media action from the toolbar" },
                new("missing", "ignored")
            ])
        ];

        public Task ExecuteMenuCommandAsync(string commandId, MenuCommandContext context, CancellationToken cancellationToken)
        {
            Executions++;
            return Task.CompletedTask;
        }
    }
}
