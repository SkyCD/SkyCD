using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using SkyCD.Documents;
using SkyCD.Documents.Collections;
using SkyCD.Documents.Enum;
using SkyCD.Plugin.FileFormat.Json.Export;
using SkyCD.Presentation.Accounts;
using SkyCD.Presentation.Catalog;
using SkyCD.Presentation.Scanning;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Capabilities.FileFormats;
using Xunit;

namespace SkyCD.App.Tests;

public sealed class InternetSourceRefreshTests
{
    [Fact]
    public void DefaultsAndIntervalsArePerSource()
    {
        var now = DateTimeOffset.Parse("2026-11-30T12:00:00Z");
        var account = new CatalogDocument
        {
            Type = CatalogDocumentType.Folder,
            Properties = new PropertiesCollection
            {
                [CatalogAccountReader.ProviderKey] = "jetbrains",
                [CatalogAccountReader.KeyKey] = "default",
                [CatalogAccountReader.LastSyncKey] = now.AddMinutes(-10).ToString("O"),
                [InternetSourceRefreshSettings.IntervalKey] = 15L
            }
        };
        var remote = MakeRemoteRoot();

        Assert.True(InternetSourceRefreshSettings.IsEnabled(account));
        Assert.False(InternetSourceRefreshSettings.IsEnabled(remote));
        Assert.False(InternetSourceRefreshSettings.IsDue(account, now));
        Assert.True(InternetSourceRefreshSettings.IsDue(account, now.AddMinutes(5)));

        account.Properties[InternetSourceRefreshSettings.EnabledKey] = false;
        Assert.False(InternetSourceRefreshSettings.IsDue(account, now.AddHours(1)));
    }

    [Fact]
    public async Task JsonReopenPreservesAutomaticRefreshPreference()
    {
        var source = MakeRemoteRoot();
        source.Properties[InternetSourceRefreshSettings.EnabledKey] = true;
        var plugin = new JsonCatalogPlugin();
        await using var target = new MemoryStream();
        var write = await plugin.WriteAsync(new FileFormatWriteRequest
        {
            FormatId = "skycd-json",
            Target = target,
            Payload = CatalogSaveSnapshot.BuildRows([source])
        });
        Assert.True(write.Success, write.Error);

        target.Position = 0;
        var payload = await CatalogImportTests.ReadExportedJsonPayloadAsync(target);

        var reopened = Assert.Single(CatalogImportTests.Extract(payload));
        Assert.True(Assert.IsType<bool>(reopened.Properties[InternetSourceRefreshSettings.EnabledKey]));
        Assert.True(InternetSourceRefreshSettings.IsDue(reopened, DateTimeOffset.UtcNow));
    }

    [Theory]
    [InlineData("true", true)]
    [InlineData("false", false)]
    public void ReadsPreferenceFromPreviouslyImportedCatalogs(string storedValue, bool expected)
    {
        var source = MakeRemoteRoot();
        source.Properties[InternetSourceRefreshSettings.EnabledKey] = storedValue;

        Assert.Equal(expected, InternetSourceRefreshSettings.IsEnabled(source));
    }

    [Fact]
    public async Task ReopenedLegacyWebDavSourceUsesItsStringAnonymousFlag()
    {
        await using var catalog = new MemoryStream(System.Text.Encoding.UTF8.GetBytes("""
            {"schemaVersion":"skycd.catalog.v1","payload":[
                {"NodeId":"remote","Kind":"NetworkFolder","Name":"WebDAV","Properties":{
                    "InternetSourceAddress":"webdav://example.invalid/public",
                    "InternetSourceAnonymous":"true",
                    "InternetSourceKeepUpdated":true
                }}
            ]}
            """));
        var payload = await CatalogImportTests.ReadExportedJsonPayloadAsync(catalog);
        var reopened = Assert.Single(CatalogImportTests.Extract(payload));
        Assert.Equal("true", Assert.IsType<string>(reopened.Properties[InternetSourceRefreshSettings.AnonymousKey]));
        Assert.True(InternetSourceRefreshSettings.IsAnonymous(reopened));
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData("false", false)]
    [InlineData("invalid", false)]
    [InlineData(null, false)]
    public void ReadsAnonymousFlagOnlyWhenExplicitlyTrue(object? legacyValue, bool expected)
    {
        var source = MakeRemoteRoot();
        if (legacyValue is not null)
        {
            source.Properties[InternetSourceRefreshSettings.AnonymousKey] = legacyValue;
        }

        Assert.Equal(expected, InternetSourceRefreshSettings.IsAnonymous(source));
    }

    [Fact]
    public void MagixManualRefreshFollowsConnectivityWhileCatalogContentsRemainVisible()
    {
        var account = new CatalogDocument
        {
            Id = "magix-account",
            Name = "MAGIX",
            Type = CatalogDocumentType.Folder,
            Properties = new PropertiesCollection
            {
                [CatalogAccountReader.ProviderKey] = "magix",
                [CatalogAccountReader.KeyKey] = "saved-account"
            }
        };
        var product = new CatalogDocument { Id = "product", Name = "Saved product", ParentId = account.Id, Type = CatalogDocumentType.File };
        var remote = MakeRemoteRoot();
        using var catalog = MainWindowViewModel.CreateForInMemoryCatalog([account, product, remote]);
        var command = catalog.RefreshInternetSourceCommand;
        var availabilityChanges = 0;
        command.CanExecuteChanged += (_, _) => availabilityChanges++;

        Assert.True(command.CanExecute(account.Id));

        catalog.SetInternetSourceNetworkOnline(false);
        Assert.False(command.CanExecute(account.Id));
        Assert.True(command.CanExecute(remote.Id));
        Assert.Contains(catalog.GetAllCatalogEntries(), entry => entry.Id == product.Id);

        catalog.SetInternetSourceNetworkOnline(true);
        Assert.True(command.CanExecute(account.Id));
        Assert.Equal(2, availabilityChanges);
    }

    [Fact]
    public void AddDestinationRejectsSourceRootsAndTheirNestedFolders()
    {
        var source = MakeRemoteRoot();
        var child = new CatalogDocument { Id = "child", Name = "Child", ParentId = source.Id, Type = CatalogDocumentType.Folder };
        var nested = new CatalogDocument { Id = "nested", Name = "Nested", ParentId = child.Id, Type = CatalogDocumentType.Folder };
        var local = new CatalogDocument { Id = "local", Name = "Local", Type = CatalogDocumentType.Folder };
        using var catalog = MainWindowViewModel.CreateForInMemoryCatalog([source, child, nested, local]);

        Assert.False(catalog.CanAddToCatalogParent(source.Id));
        Assert.False(catalog.CanAddToCatalogParent(child.Id));
        Assert.False(catalog.CanAddToCatalogParent(nested.Id));
        Assert.True(catalog.CanAddToCatalogParent(local.Id));
        Assert.True(catalog.CanAddToCatalogParent(null));
    }

    [Fact]
    public void RefreshPreservesTheRootAndReconcilesOnlySourceOwnedEntries()
    {
        var source = MakeRemoteRoot();
        var original = RemoteFile("old-id", "keep", source.Id, 5);
        original.Properties["Comment"] = "Saved note";
        var removed = RemoteFile("stale-id", "remove", source.Id, 5);
        var manual = new CatalogDocument { Id = "manual-id", Name = "Manual", ParentId = source.Id };
        using var catalog = MainWindowViewModel.CreateForInMemoryCatalog([source, original, removed, manual]);
        var attempt = DateTimeOffset.Parse("2026-11-30T12:00:00Z");

        catalog.CompleteInternetSourceRefresh(source, attempt, null, "Connection failed");
        Assert.Equal(4, catalog.GetAllCatalogEntries().Count);
        Assert.Equal("Connection failed", catalog.GetInternetSource(source.Id)?.Properties[InternetSourceRefreshSettings.ErrorKey]);

        catalog.CompleteInternetSourceRefresh(source, attempt.AddMinutes(1),
        [
            new CatalogDocument { Id = "new-root", Name = "Scanned", Type = CatalogDocumentType.NetworkFolder },
            RemoteFile("new-id", "keep", "new-root", 12),
            RemoteFile("added-id", "add", "new-root", 8)
        ], null);

        var saved = catalog.GetAllCatalogEntries().ToDictionary(document => document.Id);
        Assert.Equal("Saved folder", saved[source.Id].Name);
        Assert.False(saved[source.Id].Properties.ContainsKey(InternetSourceRefreshSettings.ErrorKey));
        Assert.Equal(12, saved[original.Id].Size);
        Assert.Equal("Saved note", saved[original.Id].Properties["Comment"]);
        Assert.Equal(source.Id, saved["added-id"].ParentId);
        Assert.Contains(manual.Id, saved.Keys);
        Assert.DoesNotContain(removed.Id, saved.Keys);
    }

    [Fact]
    public void InternetSourceFileDropFollowsTheOwningSourcesKeepUpdatedSetting()
    {
        var source = MakeRemoteRoot();
        var folder = new CatalogDocument
        {
            Id = "folder",
            Name = "folder",
            ParentId = source.Id,
            Type = CatalogDocumentType.Folder,
            Properties = new PropertiesCollection
            {
                [InternetSourceRefreshSettings.OwnerKey] = "source-owner"
            }
        };
        var file = RemoteFile("file", "file.txt", folder.Id, 24);
        using var catalog = MainWindowViewModel.CreateForInMemoryCatalog([source, folder, file]);

        Assert.False(ResolveFile().CanDrop);

        catalog.ToggleInternetSourceRefreshCommand.Execute(source.Id);

        var download = ResolveFile();
        Assert.True(download.CanDrop);
        Assert.Equal(source.Id, download.Source.Id);
        Assert.Equal("folder/file.txt", download.Path);

        catalog.ToggleInternetSourceRefreshCommand.Execute(source.Id);

        Assert.False(ResolveFile().CanDrop);

        InternetSourceFile ResolveFile() => Assert.IsType<InternetSourceFile>(catalog.GetInternetSourceFile(file.Id));
    }

    [Fact]
    public async Task EnablingAutoSyncRequiresUnlockingTheCatalog()
    {
        var source = MakeRemoteRoot();
        using var catalog = MainWindowViewModel.CreateForInMemoryCatalog([source]);
        catalog.HasLockedCatalogProperties = true;
        var prompts = 0;
        catalog.UnlockCatalogPropertiesAsync = () =>
        {
            prompts++;
            return Task.FromResult(false);
        };

        await catalog.ToggleInternetSourceRefreshCommand.ExecuteAsync(source.Id);
        Assert.Equal(1, prompts);
        Assert.False(InternetSourceRefreshSettings.IsEnabled(catalog.GetInternetSource(source.Id)!));

        catalog.UnlockCatalogPropertiesAsync = () =>
        {
            catalog.HasLockedCatalogProperties = false;
            return Task.FromResult(true);
        };
        await catalog.ToggleInternetSourceRefreshCommand.ExecuteAsync(source.Id);
        Assert.True(InternetSourceRefreshSettings.IsEnabled(catalog.GetInternetSource(source.Id)!));
    }

    [Fact]
    public void LockedCatalogBlocksAnOtherwiseValidAddToList()
    {
        using var dialog = new AddToListDialogViewModel
        {
            SourceMode = AddToListSourceMode.TitleOnly,
            MediaName = "Catalog item",
            IsCatalogLocked = true
        };

        Assert.False(dialog.CanConfirm);
        Assert.False(dialog.ConfirmCommand.CanExecute(null));
        Assert.False(string.IsNullOrWhiteSpace(dialog.ValidationMessage));
        dialog.IsCatalogLocked = false;
        Assert.True(dialog.CanConfirm);
    }

    [Theory]
    [InlineData(null, null, "original folder/original.txt")]
    [InlineData(null, "/files/old-path.txt", "/files/old-path.txt")]
    [InlineData("/redirected/original.txt", "/files/old-path.txt", "/redirected/original.txt")]
    public void InternetSourceFileUsesImportedPathAfterRename(
        string? storedPath, string? legacyFullName, string expectedPath)
    {
        var root = MakeRemoteRoot();
        var folder = new CatalogDocument
        {
            Id = "folder",
            ParentId = root.Id,
            Name = "Renamed folder",
            Type = CatalogDocumentType.Folder,
            Properties = new PropertiesCollection
            {
                [InternetSourceRefreshSettings.OwnerKey] = "source-owner",
                [InternetSourceRefreshSettings.EntryNameKey] = "original folder",
            }
        };
        var file = new CatalogDocument
        {
            Id = "file",
            ParentId = folder.Id,
            Name = "Renamed.txt",
            Type = CatalogDocumentType.File,
            Size = 24,
            Properties = new PropertiesCollection
            {
                [InternetSourceRefreshSettings.OwnerKey] = "source-owner",
                [InternetSourceRefreshSettings.EntryNameKey] = "original.txt",
                [InternetSourceRefreshSettings.FilePathKey] = storedPath,
                ["FullName"] = legacyFullName,
            }
        };
        var catalog = new[] { root, folder }.ToDictionary(document => document.Id);

        var download = Assert.IsType<InternetSourceFile>(
            InternetSourceFile.Resolve(file, id => catalog.GetValueOrDefault(id)));

        Assert.Same(root, download.Source);
        Assert.Equal("Renamed.txt", download.Name);
        Assert.Equal(expectedPath, download.Path);

        folder.Properties[InternetSourceRefreshSettings.OwnerKey] = "different-source";
        Assert.Null(InternetSourceFile.Resolve(file, id => catalog.GetValueOrDefault(id)));
    }

    [Theory]
    [InlineData("https://downloads.magix.com/installer.exe", true)]
    [InlineData("https://downloads.magix.com.attacker.invalid/installer.exe", false)]
    [InlineData("https://user@downloads.magix.com/installer.exe", false)]
    [InlineData("https://downloads.magix.com/installer.exe?token=secret", false)]
    [InlineData("http://downloads.magix.com/installer.exe", false)]
    public void InternetSourceFileOffersOnlyValidatedMagixAssets(string address, bool expected)
    {
        var root = new CatalogDocument
        {
            Id = "magix-account",
            Type = CatalogDocumentType.Folder,
            Properties = new PropertiesCollection
            {
                [CatalogAccountReader.ProviderKey] = "magix",
                [CatalogAccountReader.KeyKey] = "account"
            }
        };
        var file = new CatalogDocument
        {
            Id = "installer",
            ParentId = root.Id,
            Name = "Installer.exe",
            Type = CatalogDocumentType.File,
            Properties = new PropertiesCollection(root.Properties)
            {
                ["URL"] = address,
            }
        };

        var download = InternetSourceFile.Resolve(file, id => id == root.Id ? root : null);
        Assert.Equal(expected, download is not null);
        if (download is not null)
        {
            Assert.Equal(address, download.Address);
            Assert.Null(download.Path);
        }
    }

    private static CatalogDocument MakeRemoteRoot() => new()
    {
        Id = "source-id",
        Name = "Saved folder",
        Type = CatalogDocumentType.NetworkFolder,
        Properties = new PropertiesCollection
        {
            [InternetSourceRefreshSettings.AddressKey] = "sftp://example.invalid/files",
            [InternetSourceRefreshSettings.OwnerKey] = "source-owner"
        }
    };

    private static CatalogDocument RemoteFile(string id, string name, string parent, long size) => new()
    {
        Id = id,
        Name = name,
        ParentId = parent,
        Size = size,
        Properties = new PropertiesCollection { [InternetSourceRefreshSettings.OwnerKey] = "source-owner" }
    };
}
