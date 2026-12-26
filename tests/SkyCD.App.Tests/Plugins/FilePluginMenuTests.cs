using SkyCD.TestSupport;
using System;
using KnownPropertyKeys = SkyCD.SDK.Database.Catalog.Properties.KnownPropertyKeys;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Documents;
using SkyCD.Documents.Collections;
using SkyCD.Documents.Enum;
using SkyCD.Plugin.Host.Menu;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.UI.Menu;

using Xunit;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.Database.Catalog.Items;

namespace SkyCD.App.Tests;

public class FilePluginMenuTests
{
    private const string NfoKey = "file_plugin_demo.nfo";
    private const string DescriptionKey = "file_plugin_demo.description";

    [Fact]
    public void FileLocationContributions_AreGroupedBetweenSeparatorsInOrder()
    {
        using var vm = MainWindowViewModel.CreateForInMemoryCatalog(TestCatalogEntries.Default());
        vm.RefreshPluginMenuServices(new MenuExtensionManager([new FileMenuPlugin()]));

        var items = vm.FileMenuItems.ToList();
        var first = items.FindIndex(item => item.Key == NfoKey);
        var second = items.FindIndex(item => item.Key == DescriptionKey);

        Assert.True(first > 1);
        Assert.Equal(first + 1, second);
        Assert.Equal("Generate .nfo...", items[first].Header);
        Assert.Equal("Write an NFO file for the selected item", items[first].Description);
        Assert.Equal("Generate description...", items[second].Header);
        Assert.Null(items[second].Description);
        Assert.Equal("-", items[first - 1].Header);
        Assert.NotEqual("-", items[first - 2].Header);
        Assert.Equal("-", items[second + 1].Header);
    }

    [Fact]
    public void FileLocationContributions_WithoutLocalFileRequirement_AreNotGated()
    {
        using var vm = MainWindowViewModel.CreateForInMemoryCatalog(Catalog());
        vm.RefreshPluginMenuServices(new MenuExtensionManager([new FileMenuPlugin(requiresLocalFile: false)]));

        vm.SelectedTreeNode = vm.TreeNodes[0].Children.Single(node => node.Key == "files");

        Assert.True(MenuItem(vm, NfoKey).IsEnabled);
    }

    [Theory]
    [InlineData("notes.txt", "files", true)]
    [InlineData("remote.bin", "nas", false)]
    [InlineData("unknown.txt", "files", false)]
    [InlineData("movie.mkv", "files", false)]
    [InlineData("subfolder", "files", false)]
    [InlineData("link", "files", false)]
    public void RequiresLocalFile_IsEnabledOnlyForLocalFiles(string entryName, string folderKey, bool expected)
    {
        using var vm = MainWindowViewModel.CreateForInMemoryCatalog(Catalog());
        vm.RefreshPluginMenuServices(new MenuExtensionManager([new FileMenuPlugin()]));

        vm.SelectedTreeNode = vm.TreeNodes[0].Children.Single(node => node.Key == folderKey);
        vm.SelectedBrowserItem = vm.BrowserItems.Single(item => item.Name == entryName);

        Assert.Equal(expected, MenuItem(vm, NfoKey).IsEnabled);
        Assert.Equal(expected, MenuItem(vm, DescriptionKey).IsEnabled);
    }

    private static MainMenuItemViewModel MenuItem(MainWindowViewModel vm, string key) =>
        vm.FileMenuItems.Single(item => item.Key == key);

    [Theory]
    [InlineData("unknown.txt", "files", "unknown")]
    [InlineData("remote.bin", "nas", "remote")]
    [InlineData("subfolder", "files", null)]
    public async Task AvailabilityCallback_PassesTheSelectedFileEvenWithoutALocalSource(string name, string folder, string? entryId)
    {
        using var vm = MainWindowViewModel.CreateForInMemoryCatalog(Catalog());
        var plugin = new FileMenuPlugin(requiresLocalFile: false, canExecute: HasSingleCatalogFile);
        vm.RefreshPluginMenuServices(new MenuExtensionManager([plugin]));
        vm.SelectedTreeNode = vm.TreeNodes[0].Children.Single(node => node.Key == folder);
        vm.SelectedBrowserItem = vm.BrowserItems.Single(item => item.Name == name);

        Assert.Equal(entryId is not null, MenuItem(vm, NfoKey).IsEnabled);
        Assert.Equal(entryId is not null, MenuItem(vm, DescriptionKey).IsEnabled);
        await vm.ExecutePluginMenuCommandAsync("demo.nfo");
        Assert.Equal(entryId, plugin.LastEntryId);
    }

    [Fact]
    public async Task AvailabilityCallback_DisablesTheMenuAndBlocksExecutionForMultipleFiles()
    {
        using var vm = MainWindowViewModel.CreateForInMemoryCatalog(Catalog());
        var plugin = new FileMenuPlugin(requiresLocalFile: false, canExecute: HasSingleCatalogFile);
        vm.RefreshPluginMenuServices(new MenuExtensionManager([plugin]));
        vm.SelectedTreeNode = vm.TreeNodes[0].Children.Single(node => node.Key == "files");
        var notes = vm.BrowserItems.Single(item => item.Id == "notes");
        vm.SelectedBrowserItem = notes;
        Assert.True(MenuItem(vm, NfoKey).IsEnabled);

        vm.SelectedBrowserItems = new List<CatalogDocument> { notes, vm.BrowserItems.Single(item => item.Id == "unknown") };

        Assert.False(MenuItem(vm, NfoKey).IsEnabled);
        await vm.ExecutePluginMenuCommandAsync("demo.nfo");
        Assert.Null(plugin.LastEntryId);
    }

    [Fact]
    public async Task AvailabilityCallback_ChecksSpecificItemsAndReevaluatesBeforeExecution()
    {
        using var vm = MainWindowViewModel.CreateForInMemoryCatalog(Catalog());
        var available = true;
        var plugin = new FileMenuPlugin(requiresLocalFile: false,
            canExecute: selection => available && selection.ToArray() is [{ Id: "notes" }]);
        vm.RefreshPluginMenuServices(new MenuExtensionManager([plugin]));
        vm.SelectedTreeNode = vm.TreeNodes[0].Children.Single(node => node.Key == "files");
        vm.SelectedBrowserItem = vm.BrowserItems.Single(item => item.Id == "unknown");
        Assert.False(MenuItem(vm, NfoKey).IsEnabled);

        vm.SelectedBrowserItem = vm.BrowserItems.Single(item => item.Id == "notes");
        Assert.True(MenuItem(vm, NfoKey).IsEnabled);

        available = false;
        await vm.ExecutePluginMenuCommandAsync("demo.nfo");
        Assert.Null(plugin.LastEntryId);

        vm.RefreshTopMenuState();
        Assert.False(MenuItem(vm, NfoKey).IsEnabled);
    }

    private static bool HasSingleCatalogFile(IReadOnlyCollection<CatalogItem> selection) =>
        selection.ToArray() is [{ Kind: CatalogItemKind.File }];

    private static IReadOnlyList<CatalogDocument> Catalog()
    {
        static PropertiesCollection Path(string value) =>
            new(new Dictionary<string, object?> { [KnownPropertyKeys.FullName] = value });

        return
        [
            new CatalogDocument
            {
                Id = "library",
                Name = "Library",
                ParentId = null,
                Type = CatalogDocumentType.Folder,
                ChildrenCount = 2
            },
            new CatalogDocument
            {
                Id = "files",
                Name = "Files",
                ParentId = "library",
                Type = CatalogDocumentType.Folder,
                ChildrenCount = 5
            },
            new CatalogDocument
            {
                Id = "notes",
                Name = "notes.txt",
                ParentId = "files",
                Type = CatalogDocumentType.File,
                Size = 120,
                Properties = Path(@"C:\media\notes.txt")
            },
            new CatalogDocument
            {
                Id = "unknown",
                Name = "unknown.txt",
                ParentId = "files",
                Type = CatalogDocumentType.File,
                Size = 300
            },
            new CatalogDocument
            {
                Id = "movie",
                Name = "movie.mkv",
                ParentId = "files",
                Type = CatalogDocumentType.Media,
                Size = 900,
                Properties = Path(@"C:\media\movie.mkv")
            },
            new CatalogDocument
            {
                Id = "subfolder",
                Name = "subfolder",
                ParentId = "files",
                Type = CatalogDocumentType.Folder,
                ChildrenCount = 0,
                Properties = Path(@"C:\media\subfolder")
            },
            new CatalogDocument
            {
                Id = "link",
                Name = "link",
                ParentId = "files",
                Type = CatalogDocumentType.NetworkResource,
                Properties = Path(@"\\server\share\link")
            },
            new CatalogDocument
            {
                Id = "nas",
                Name = "NAS",
                ParentId = "library",
                Type = CatalogDocumentType.NetworkFolder,
                ChildrenCount = 1,
                Properties = Path(@"\\server\share")
            },
            new CatalogDocument
            {
                Id = "remote",
                Name = "remote.bin",
                ParentId = "nas",
                Type = CatalogDocumentType.File,
                Size = 42,
                Properties = Path(@"\\server\share\remote.bin")
            }
        ];
    }

    private sealed class FileMenuPlugin(bool requiresLocalFile = true, Func<IReadOnlyCollection<CatalogItem>, bool>? canExecute = null) : IMenuPluginCapability
    {
        public string? LastEntryId { get; private set; }

        public IReadOnlyCollection<IPositionedMenuItem> MenuContributions =>
        [
            new TestMenuItem("demo.nfo", "Generate .nfo...", "File", 10)
            {
                Description = "Write an NFO file for the selected item",
                Enabled = (catalog, selection) => Task.FromResult((!requiresLocalFile || IsLocalFile(catalog, selection)) && (canExecute?.Invoke(selection) ?? true)),
                Execute = (_, selection, _) => RecordAsync(selection)
            },
            new TestMenuItem("demo.description", "Generate description...", "File", 20)
            {
                Enabled = (catalog, selection) => Task.FromResult((!requiresLocalFile || IsLocalFile(catalog, selection)) && (canExecute?.Invoke(selection) ?? true)),
                Execute = (_, selection, _) => RecordAsync(selection)
            }
        ];

        private Task RecordAsync(IReadOnlyCollection<CatalogItem> selection)
        {
            LastEntryId = selection.SingleOrDefault()?.Id;
            return Task.CompletedTask;
        }

        private static bool IsLocalFile(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection)
        {
            if (selection.ToArray() is not [{ Kind: CatalogItemKind.File } file] ||
                !file.Properties.TryGetValue(KnownPropertyKeys.FullName, out var path) || string.IsNullOrWhiteSpace(path?.ToString())) return false;
            var parentId = file.ParentId;
            while (parentId is not null && catalog.Items.FindById(parentId) is { } parent)
            {
                if (parent.Kind == CatalogItemKind.NetworkFolder) return false;
                parentId = parent.ParentId;
            }
            return true;
        }
    }
}
