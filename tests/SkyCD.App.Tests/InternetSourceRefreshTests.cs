using System.Collections.Generic;
using SkyCD.Core.Catalog;
using System;
using System.IO;
using System.Threading.Tasks;
using SkyCD.Documents;
using SkyCD.Documents.Collections;
using SkyCD.Documents.Enum;
using SkyCD.Presentation.ViewModels;
using SkyCD.TestSupport;
using Xunit;

namespace SkyCD.App.Tests;

public sealed class InternetSourceRefreshTests
{
    [Fact]
    public void DefaultsAndIntervalsArePerSource()
    {
        var now = DateTimeOffset.Parse("2026-11-30T12:00:00Z");
        var updatedSource = MakeRemoteRoot();
        updatedSource.Properties[InternetSourceRefreshSettings.EnabledKey] = true;
        updatedSource.Properties[InternetSourceRefreshSettings.LastAttemptKey] = now.AddMinutes(-10).ToString("O");
        updatedSource.Properties[InternetSourceRefreshSettings.IntervalKey] = 15L;
        var remote = MakeRemoteRoot();

        Assert.True(InternetSourceRefreshSettings.IsEnabled(updatedSource));
        Assert.False(InternetSourceRefreshSettings.IsEnabled(remote));
        Assert.False(InternetSourceRefreshSettings.IsDue(updatedSource, now));
        Assert.True(InternetSourceRefreshSettings.IsDue(updatedSource, now.AddMinutes(5)));

        updatedSource.Properties[InternetSourceRefreshSettings.EnabledKey] = false;
        Assert.False(InternetSourceRefreshSettings.IsDue(updatedSource, now.AddHours(1)));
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

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AddDestinationRejectsSourceRootsAndTheirNestedFolders(bool liveSource)
    {
        var source = liveSource
            ? new CatalogDocument
            {
                Id = "source-id",
                Name = "Live folder",
                Type = CatalogDocumentType.Folder,
                Properties =
                {
                    [CatalogRecordProjection.SourceTypeProperty] = "test.internet",
                    [SkyCD.SDK.Properties.KnownPropertyKeys.LiveSourceConfiguration] = new Dictionary<string, object?>
                    {
                        [SkyCD.SDK.Capabilities.Sources.LiveSourceConfiguration.IsEnabledProperty] = true
                    }
                }
            }
            : MakeRemoteRoot();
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

}
