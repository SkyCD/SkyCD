using KnownPropertyKeys = SkyCD.SDK.Database.Catalog.Properties.KnownPropertyKeys;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Text.Json;
using SkyCD.Documents;
using SkyCD.Documents.Collections;
using SkyCD.Documents.Enum;
using SkyCD.Presentation.Sources;
using SkyCD.Presentation.ViewModels;
using Xunit;

namespace SkyCD.App.Tests;

public class OriginalLocationServiceTests
{
    private static string VolumeRoot => Path.Combine(Path.GetTempPath(), "skycd-original-location", "volume");

    private static string OriginalFile => Full(VolumeRoot, "Music", "song.mp3");

    [Fact]
    public void OpensFileAtRecordedSource()
    {
        var opened = new List<string>();
        var service = new OriginalLocationService(
            fileExists: path => string.Equals(path, OriginalFile, StringComparison.Ordinal),
            directoryExists: _ => false,
            openPath: opened.Add);
        var root = Volume(VolumeRoot);
        var entry = FileEntry(OriginalFile);

        var attempt = service.Open(entry, [root, entry]);

        Assert.Equal(OriginalLocationStatus.Opened, attempt.Status);
        Assert.Equal(OriginalFile, Assert.Single(opened));
        var candidate = Assert.Single(attempt.Target.Candidates);
        Assert.True(candidate.IsOriginal);
        Assert.Equal(VolumeRoot, candidate.SourcePath);
    }

    [Fact]
    public void PrefersRecordedFullNameOverDisplayNames()
    {
        var opened = new List<string>();
        var actual = Full(VolumeRoot, "Music", "actual-file.mp3");
        var service = new OriginalLocationService(
            fileExists: path => path == actual,
            directoryExists: _ => false,
            openPath: opened.Add);
        var root = Volume(VolumeRoot);
        var entry = FileEntry(actual, name: "Renamed.mp3");

        var attempt = service.Open(entry, [root, entry]);

        Assert.Equal(OriginalLocationStatus.Opened, attempt.Status);
        Assert.Equal(actual, Assert.Single(opened));
    }

    [Fact]
    public void FallsBackToAlternateSourceWhenOriginalIsOffline()
    {
        var alternate = Path.Combine(Path.GetTempPath(), "skycd-original-location", "copy");
        var alternateFile = Full(alternate, "Music", "song.mp3");
        var opened = new List<string>();
        var service = new OriginalLocationService(
            fileExists: path => path == alternateFile,
            directoryExists: _ => false,
            openPath: opened.Add);
        var root = Volume(VolumeRoot, alternate);
        var entry = FileEntry(OriginalFile);

        var attempt = service.Open(entry, [root, entry]);

        Assert.Equal(OriginalLocationStatus.Opened, attempt.Status);
        Assert.Equal(alternateFile, Assert.Single(opened));
        Assert.Equal(2, attempt.Target.Candidates.Count);
        Assert.False(attempt.Target.Candidates[1].IsOriginal);
    }

    [Fact]
    public void OpensFolderThroughDirectoryProbe()
    {
        var folder = Full(VolumeRoot, "Music");
        var opened = new List<string>();
        var service = new OriginalLocationService(
            fileExists: _ => false,
            directoryExists: path => path == folder,
            openPath: opened.Add);
        var root = Volume(VolumeRoot);
        var entry = new CatalogDocument
        {
            Id = "music",
            ParentId = root.Id,
            Name = "Music",
            Type = CatalogDocumentType.Folder
        };

        var attempt = service.Open(entry, [root, entry]);

        Assert.Equal(OriginalLocationStatus.Opened, attempt.Status);
        Assert.Equal(folder, Assert.Single(opened));
    }

    [Fact]
    public void ReportsMissingWhenNoCandidateExists()
    {
        var opened = new List<string>();
        var service = new OriginalLocationService(fileExists: _ => false, directoryExists: _ => false,
            openPath: opened.Add);
        var root = Volume(VolumeRoot);
        var entry = FileEntry(OriginalFile);

        var attempt = service.Open(entry, [root, entry]);

        Assert.Equal(OriginalLocationStatus.Missing, attempt.Status);
        Assert.Empty(opened);
    }

    [Fact]
    public void ReportsNoSourcePathForEntryWithoutVolume()
    {
        var service = new OriginalLocationService(fileExists: _ => false, directoryExists: _ => false,
            openPath: _ => { });
        var entry = new CatalogDocument { Id = "loose", Name = "song.mp3", Type = CatalogDocumentType.File };

        var attempt = service.Open(entry, [entry]);

        Assert.Equal(OriginalLocationStatus.NoSourcePath, attempt.Status);
        Assert.Empty(attempt.Target.Candidates);
    }

    [Fact]
    public void RejectsCatalogNamesThatEscapeTheSourceRoot()
    {
        var probed = new List<string>();
        var service = new OriginalLocationService(
            fileExists: path =>
            {
                probed.Add(path);
                return true;
            },
            directoryExists: _ => false,
            openPath: _ => probed.Add("opened"));
        var root = Volume(VolumeRoot);
        var escapeFolder = new CatalogDocument
        {
            Id = "escape",
            ParentId = root.Id,
            Name = "..",
            Type = CatalogDocumentType.Folder
        };
        var entry = new CatalogDocument
        {
            Id = "secret",
            ParentId = escapeFolder.Id,
            Name = "secret.txt",
            Type = CatalogDocumentType.File
        };

        var attempt = service.Open(entry, [root, escapeFolder, entry]);

        Assert.Equal(OriginalLocationStatus.NoSourcePath, attempt.Status);
        Assert.Empty(attempt.Target.Candidates);
        Assert.Empty(probed);
    }

    [Fact]
    public void ReportsAccessDeniedWhenLaunchIsForbidden()
    {
        var service = new OriginalLocationService(
            fileExists: _ => true,
            directoryExists: _ => false,
            openPath: _ => throw new UnauthorizedAccessException("denied"));
        var root = Volume(VolumeRoot);
        var entry = FileEntry(OriginalFile);

        var attempt = service.Open(entry, [root, entry]);

        Assert.Equal(OriginalLocationStatus.AccessDenied, attempt.Status);
        Assert.Equal(OriginalFile, attempt.OpenedPath);
        Assert.False(string.IsNullOrEmpty(attempt.ErrorMessage));
    }

    [Fact]
    public void ReportsFailureWhenNoHandlerIsAssociated()
    {
        var service = new OriginalLocationService(
            fileExists: _ => true,
            directoryExists: _ => false,
            openPath: _ => throw new Win32Exception(1155));
        var root = Volume(VolumeRoot);
        var entry = FileEntry(OriginalFile);

        var attempt = service.Open(entry, [root, entry]);

        Assert.Equal(OriginalLocationStatus.Failed, attempt.Status);
        Assert.False(string.IsNullOrEmpty(attempt.ErrorMessage));
    }

    [Fact]
    public void NetworkRecordedSourceHasNoLocalOriginal()
    {
        var service = new OriginalLocationService(fileExists: _ => true, directoryExists: _ => false,
            openPath: _ => { });
        var root = Volume("ftp://example.test/share");
        var entry = FileEntry(null);

        var target = service.Resolve(entry, [root, entry]);

        Assert.Null(target.OriginalSourcePath);
        Assert.Empty(target.Candidates);
    }

    [Fact]
    public void IgnoresInvalidPersistedAlternatePaths()
    {
        var root = Volume(VolumeRoot);
        var broken = root.WithProperties(new PropertiesCollection(root.Properties)
        {
            [OriginalLocationService.AlternateSourcePathsPropertyKey] = "{not json"
        });
        var relative = root.WithProperties(new PropertiesCollection(root.Properties)
        {
            [OriginalLocationService.AlternateSourcePathsPropertyKey] =
                JsonSerializer.Serialize(new[] { "relative/path", Path.Combine(Path.GetTempPath(), "kept") })
        });

        Assert.Empty(OriginalLocationService.ReadAlternateSourcePaths(broken));
        Assert.Equal(new[] { Path.Combine(Path.GetTempPath(), "kept") },
            OriginalLocationService.ReadAlternateSourcePaths(relative));
    }

    [Fact]
    public void PersistsAlternatePathsWithoutTouchingTheOriginalEntry()
    {
        var alternate = Path.Combine(Path.GetTempPath(), "skycd-alternate-disc");
        var root = Volume(VolumeRoot);

        var updated = OriginalLocationService.WithAlternateSourcePaths(root,
            [alternate + Path.DirectorySeparatorChar, "relative", " ", alternate]);

        Assert.Equal(new[] { alternate }, OriginalLocationService.ReadAlternateSourcePaths(updated));
        Assert.DoesNotContain(OriginalLocationService.AlternateSourcePathsPropertyKey, root.Properties.Keys);
        Assert.Equal(VolumeRoot, root.Properties[KnownPropertyKeys.RootDirectory]);

        var cleared = OriginalLocationService.WithAlternateSourcePaths(updated, []);
        Assert.Empty(OriginalLocationService.ReadAlternateSourcePaths(cleared));
        Assert.DoesNotContain(OriginalLocationService.AlternateSourcePathsPropertyKey, cleared.Properties.Keys);
    }

    private static CatalogDocument Volume(string? recordedRoot, params string[] alternatePaths)
    {
        var root = new CatalogDocument
        {
            Id = "volume",
            Name = "Audio disc",
            Type = CatalogDocumentType.Folder,
            Properties = recordedRoot is null
                ? new PropertiesCollection()
                : new PropertiesCollection { [KnownPropertyKeys.RootDirectory] = recordedRoot }
        };
        return alternatePaths.Length == 0
            ? root
            : OriginalLocationService.WithAlternateSourcePaths(root, alternatePaths);
    }

    private static CatalogDocument FileEntry(string? fullName, string name = "song.mp3") => new()
    {
        Id = "song",
        ParentId = "volume",
        Name = name,
        Type = CatalogDocumentType.File,
        Properties = fullName is null ? new PropertiesCollection() : new PropertiesCollection { [KnownPropertyKeys.FullName] = fullName }
    };

    private static string Full(string basePath, params string[] segments) =>
        Path.GetFullPath(Path.Combine([basePath, .. segments]));
}

public class SourcePathsDialogViewModelTests
{
    private static string Alternate => Path.Combine(Path.GetTempPath(), "skycd-dialog-alternate");

    [Fact]
    public void RejectsRelativeSourcePath()
    {
        var dialog = new SourcePathsDialogViewModel("song.mp3", "Disc", VolumeRoot, [], []);
        dialog.Paths[0].Path = "relative/path";
        dialog.Paths[1].Path = Alternate;
        dialog.Paths[2].Path = "another/relative/path";

        Assert.False(dialog.TryCollectPaths(out var paths));
        Assert.Empty(paths);
        Assert.Contains("relative/path", dialog.Paths[0].ValidationMessage);
        Assert.Null(dialog.Paths[1].ValidationMessage);
        Assert.Contains("another/relative/path", dialog.Paths[2].ValidationMessage);

        dialog.Paths[0].Path = string.Empty;
        Assert.Null(dialog.Paths[0].ValidationMessage);
        Assert.NotNull(dialog.Paths[2].ValidationMessage);
    }

    [Fact]
    public void CollectsUniqueAlternatePathsAndSkipsTheOriginal()
    {
        var dialog = new SourcePathsDialogViewModel("song.mp3", "Disc", VolumeRoot, [], []);
        dialog.Paths[0].Path = Alternate;
        dialog.Paths[1].Path = Alternate + Path.DirectorySeparatorChar;
        dialog.Paths[2].Path = VolumeRoot;

        Assert.True(dialog.TryCollectPaths(out var paths));
        Assert.Equal(new[] { Alternate }, paths);
        Assert.All(dialog.Paths, row => Assert.Null(row.ValidationMessage));
    }

    [Fact]
    public void PadsRowsForEditing()
    {
        var dialog = new SourcePathsDialogViewModel("song.mp3", "Disc", VolumeRoot, [Alternate], []);
        Assert.Equal(4, dialog.Paths.Count);
        Assert.Equal(Alternate, dialog.Paths[0].Path);

        var crowded = new SourcePathsDialogViewModel("song.mp3", "Disc", VolumeRoot,
            [Alternate, Alternate + "2", Alternate + "3", Alternate + "4", Alternate + "5"], []);
        Assert.Equal(5, crowded.Paths.Count);
    }

    [Fact]
    public void ExposesOriginalSourceAndAttemptedPaths()
    {
        var attempted = Path.Combine(VolumeRoot, "Music", "song.mp3");
        var dialog = new SourcePathsDialogViewModel("song.mp3", "Disc", VolumeRoot, [], [attempted]);

        Assert.Equal(VolumeRoot, dialog.OriginalSourcePath);
        Assert.Equal(VolumeRoot, dialog.OriginalSourceDisplay);
        Assert.Equal(new[] { attempted }, dialog.AttemptedPaths);
        Assert.Contains("Disc", dialog.Title);
    }

    private static string VolumeRoot => Path.Combine(Path.GetTempPath(), "skycd-dialog-volume");
}

public class OpenFromOriginalLocationViewModelTests
{
    private static void OpenSelectedOriginalLocation(MainWindowViewModel vm)
    {
        var menu = vm.ActivePane == ActivePane.Tree ? vm.TreeContextMenuItems : vm.BrowserContextMenuItems;
        var item = Assert.Single(menu, item => item.Key == "open_from_original_location");
        item.Command!.Execute(item.CommandParameter);
    }

    private const string VolumeId = "volume";
    private const string FileId = "song";

    private static string VolumeRoot => Path.Combine(Path.GetTempPath(), "skycd-vm-original", "volume");

    private static string OriginalFile => Path.GetFullPath(Path.Combine(VolumeRoot, "Music", "song.mp3"));

    [Fact]
    public void ContextMenuOffersOpenFromOriginalLocation()
    {
        using var vm = CreateViewModel();

        Assert.Contains(vm.BrowserContextMenuItems,
            item => item.Key == "open_from_original_location" &&
                    item.BuiltInItem?.CommandId == "skycd.open-from-original-location");
        Assert.Contains(vm.TreeContextMenuItems,
            item => item.Key == "open_from_original_location" &&
                    item.BuiltInItem?.CommandId == "skycd.open-from-original-location");
    }

    [Theory]
    [InlineData(CatalogDocumentType.File)]
    [InlineData(CatalogDocumentType.NetworkResource)]
    public void BrowserContextOpensSupportedItemWhenFocusIsOnTree(CatalogDocumentType type)
    {
        using var vm = CreateViewModel(type);
        var opened = new List<string>();
        vm.OriginalLocations = new OriginalLocationService(
            fileExists: path => path == OriginalFile, directoryExists: _ => false, openPath: opened.Add);

        SelectEntry(vm);
        vm.ActivePane = ActivePane.Tree;
        var action = Assert.Single(vm.BrowserContextMenuItems,
            item => item.BuiltInItem?.CommandId == "skycd.open-from-original-location");
        Assert.True(action.Command!.CanExecute(action.CommandParameter));
        action.Command.Execute(action.CommandParameter);

        Assert.Equal(OriginalFile, Assert.Single(opened));
    }

    [Fact]
    public void MissingEntryAsksForSourcePathsAndCancelChangesNothing()
    {
        using var vm = CreateViewModel();
        var opened = new List<string>();
        vm.OriginalLocations = new OriginalLocationService(
            fileExists: _ => false, directoryExists: _ => false, openPath: opened.Add);
        SourcePathsDialogRequestedEventArgs? request = null;
        vm.SourcePathsRequested += (_, args) => request = args;

        SelectEntry(vm);
        OpenSelectedOriginalLocation(vm);

        var raised = Assert.IsType<SourcePathsDialogRequestedEventArgs>(request);
        Assert.Equal(VolumeRoot, raised.Dialog.OriginalSourcePath);
        Assert.Contains(OriginalFile, raised.Dialog.AttemptedPaths);

        raised.Complete(false, []);

        Assert.Empty(opened);
        Assert.False(vm.IsDirtyDocument);
        var root = vm.GetAllCatalogEntries().Single(document => document.Id == VolumeId);
        Assert.Empty(OriginalLocationService.ReadAlternateSourcePaths(root));
    }

    [Fact]
    public void AcceptingAlternateSourcePersistsItAndRetriesTheOpen()
    {
        var alternate = Path.Combine(Path.GetTempPath(), "skycd-vm-alternate");
        var alternateFile = Path.GetFullPath(Path.Combine(alternate, "Music", "song.mp3"));
        using var vm = CreateViewModel();
        var opened = new List<string>();
        vm.OriginalLocations = new OriginalLocationService(
            fileExists: path => path == alternateFile, directoryExists: _ => false, openPath: opened.Add);
        SourcePathsDialogRequestedEventArgs? request = null;
        vm.SourcePathsRequested += (_, args) => request = args;

        SelectEntry(vm);
        OpenSelectedOriginalLocation(vm);
        var raised = Assert.IsType<SourcePathsDialogRequestedEventArgs>(request);
        request = null;

        raised.Complete(true, [alternate]);

        Assert.Equal(alternateFile, Assert.Single(opened));
        var root = vm.GetAllCatalogEntries().Single(document => document.Id == VolumeId);
        Assert.Equal(new[] { alternate }, OriginalLocationService.ReadAlternateSourcePaths(root));
        Assert.True(vm.IsDirtyDocument);
        Assert.Null(request);
    }

    [Fact]
    public void ExistingAlternateSourceOpensWithoutAsking()
    {
        var alternate = Path.Combine(Path.GetTempPath(), "skycd-vm-existing");
        var alternateFile = Path.GetFullPath(Path.Combine(alternate, "Music", "song.mp3"));
        using var vm = CreateViewModel(alternate);
        var opened = new List<string>();
        vm.OriginalLocations = new OriginalLocationService(
            fileExists: path => path == alternateFile, directoryExists: _ => false, openPath: opened.Add);
        var requested = 0;
        vm.SourcePathsRequested += (_, _) => requested++;

        SelectEntry(vm);
        OpenSelectedOriginalLocation(vm);

        Assert.Equal(alternateFile, Assert.Single(opened));
        Assert.Equal(0, requested);
        Assert.False(vm.IsDirtyDocument);
    }

    [Fact]
    public void NetworkVolumePromptsForSourcePathsInsteadOfOpening()
    {
        using var vm = MainWindowViewModel.CreateForInMemoryCatalog(
        [
            new CatalogDocument
            {
                Id = VolumeId,
                Name = "Share",
                Type = CatalogDocumentType.Folder,
                Properties = new PropertiesCollection { [KnownPropertyKeys.RootDirectory] = "ftp://example.test/share" }
            },
            new CatalogDocument { Id = FileId, ParentId = VolumeId, Name = "song.mp3", Type = CatalogDocumentType.File }
        ]);
        vm.SelectedTreeNode = BrowserItemRenameTests.FindNode(vm, VolumeId);
        SelectEntry(vm);
        var opened = new List<string>();
        vm.OriginalLocations = new OriginalLocationService(fileExists: _ => true, directoryExists: _ => false,
            openPath: opened.Add);
        SourcePathsDialogRequestedEventArgs? request = null;
        vm.SourcePathsRequested += (_, args) => request = args;

        OpenSelectedOriginalLocation(vm);

        var raised = Assert.IsType<SourcePathsDialogRequestedEventArgs>(request);
        Assert.Null(raised.Dialog.OriginalSourcePath);
        Assert.Empty(raised.Dialog.AttemptedPaths);
        Assert.Empty(opened);
    }

    private static void SelectEntry(MainWindowViewModel vm) =>
        vm.SelectedBrowserItem = vm.BrowserItems.Single(item => item.Id == FileId);

    private static MainWindowViewModel CreateViewModel(params string[] alternatePaths) =>
        CreateViewModel(CatalogDocumentType.File, alternatePaths);

    private static MainWindowViewModel CreateViewModel(CatalogDocumentType itemType, params string[] alternatePaths)
    {
        var entries = new List<CatalogDocument>
        {
            new()
            {
                Id = VolumeId,
                Name = "Audio disc",
                Type = CatalogDocumentType.Folder,
                Properties = new PropertiesCollection { [KnownPropertyKeys.RootDirectory] = VolumeRoot }
            },
            new()
            {
                Id = FileId,
                ParentId = VolumeId,
                Name = "song.mp3",
                Type = itemType,
                Properties = new PropertiesCollection { [KnownPropertyKeys.FullName] = OriginalFile }
            }
        };
        if (alternatePaths.Length > 0)
        {
            entries[0] = OriginalLocationService.WithAlternateSourcePaths(entries[0], alternatePaths);
        }

        var vm = MainWindowViewModel.CreateForInMemoryCatalog(entries);
        vm.SelectedTreeNode = BrowserItemRenameTests.FindNode(vm, VolumeId);
        return vm;
    }
}
