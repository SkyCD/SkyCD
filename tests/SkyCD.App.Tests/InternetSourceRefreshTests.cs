using SkyCD.Core.Catalog;
using System.Threading;
using SkyCD.Plugin.Host.Media;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.SDK.Capabilities.Sources;
using SkyCD.SDK.Capabilities.Sources.Exceptions;
using KnownPropertyKeys = SkyCD.SDK.Properties.KnownPropertyKeys;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using SkyCD.Documents;
using SkyCD.Documents.Collections;
using SkyCD.Documents.Enum;
using SkyCD.Presentation.Catalog;
using SkyCD.Presentation.Scanning;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Capabilities.FileFormats;
using SkyCD.TestSupport;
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
                ["AccountProvider"] = "jetbrains",
                ["AccountKey"] = "default",
                ["AccountLastSync"] = now.AddMinutes(-10).ToString("O"),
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
        using var workspace = new TestWorkspace();
        var output = workspace.GetPath("catalog.json");
        await CatalogImportTests.WriteExportedJsonAsync(output, [source]);
        await using var target = File.OpenRead(output);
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

    [Fact]
    public async Task LegacyDownloadOpensTheProviderStreamOnlyAfterTheDrop()
    {
        var account = new CatalogDocument
        {
            Id = "legacy-account",
            Name = "Account",
            Type = CatalogDocumentType.Folder,
            Properties =
            {
                [InternetSourceRefreshSettings.LegacyAccountProviderKey] = "test",
                [InternetSourceRefreshSettings.LegacyAccountIdentifierKey] = "account"
            }
        };
        var file = new CatalogDocument
        {
            Id = "download",
            Name = "installer.exe",
            ParentId = account.Id,
            Type = CatalogDocumentType.File,
            Properties = { [KnownPropertyKeys.MimeType] = "application/x-msdownload" }
        };
        using var catalog = MainWindowViewModel.CreateForInMemoryCatalog([account, file]);
        var nonOwner = new LegacyStreamProvider(false);
        var owner = new LegacyStreamProvider(true);
        catalog.RefreshMediaServices(new MediaExtensionManager([]), fileSources: [nonOwner, owner]);
        var transfer = Assert.IsType<InternetSourceFile>(catalog.GetInternetSourceFile(file.Id));
        Assert.True(transfer.CanDrop);
        Assert.Equal(0, nonOwner.Opens);
        Assert.Equal(0, owner.Opens);

        using var destination = new MemoryStream();
        await transfer.CopyLegacyFileAsync!(destination, CancellationToken.None);

        Assert.Equal(1, nonOwner.Opens);
        Assert.Equal(1, owner.Opens);
        Assert.Equal(new byte[] { 42 }, destination.ToArray());
        Assert.Equal("application/x-msdownload", file.Properties[KnownPropertyKeys.MimeType]);
    }

    private sealed class LegacyStreamProvider(bool ownsFile) : ICatalogFileSource
    {
        public int Opens { get; private set; }

        public Task<Stream> OpenCatalogItemAsStreamAsync(CatalogRecord file, CancellationToken cancellationToken)
        {
            Assert.False(file.Properties.ContainsKey(KnownPropertyKeys.MimeType));
            Opens++;
            return ownsFile
                ? Task.FromResult<Stream>(new MemoryStream([42]))
                : Task.FromException<Stream>(new CatalogFileSourceNotSupportedException(file.Name));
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
