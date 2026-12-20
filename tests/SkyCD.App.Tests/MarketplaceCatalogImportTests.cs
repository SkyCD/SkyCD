using SkyCD.Core.Catalog;
using System.Text.Json;
using System;
using System.Collections.Generic;
using System.IO;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Couchbase.Lite;
using Microsoft.Extensions.Logging.Abstractions;
using SkyCD.App.PluginHost;
using SkyCD.Database.CouchbaseLite;
using SkyCD.Plugin.Runtime.Discovery;
using SkyCD.Plugin.Runtime.Documents;
using SkyCD.Plugin.Runtime.Factories;
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.Presentation.Catalog;
using SkyCD.App.Views;
using SkyCD.Database.CouchbaseLite.Mapping;
using SkyCD.Documents;
using SkyCD.Documents.Enum;
using SkyCD.SDK.Capabilities.FileFormats;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.Plugin.FileFormat.LegacySkyCD;
using SkyCD.Plugin.FileFormat.CompressedTextSkyCD;
using SkyCD.Plugin.Sample.CatalogFixture;
using SkyCD.Documents.Repository;
using SkyCD.Presentation.ViewModels;
using SkyCD.UI.Localization;
using SkyCD.Plugin.Host.Menu;
using SkyCD.SDK.Capabilities.Menu;
using Xunit;
using SkyCD.Plugin.FileFormat.LegacySkyCD.Models;
using SkyCD.TestSupport;
using SkyCD.TestFixtures;
using SkyCD.SDK.Models;

namespace SkyCD.App.Tests;

public sealed partial class CatalogImportTests
{
    [Theory]
    [InlineData("legacy-scd")]
    [InlineData("legacy-cscd")]
    public async Task LegacyTextImportPreservesCaseDistinctPaths(string formatId)
    {
        CatalogItem[] records =
        [
            new("upper", "Folder", CatalogItemKind.Folder),
            new("upper-file", "z.txt", CatalogItemKind.File) { ParentId = "upper", Size = 1 },
            new("lower", "folder", CatalogItemKind.Folder),
            new("lower-file", "a.txt", CatalogItemKind.File) { ParentId = "lower", Size = 1 }
        ];
        using var workspace = new TestWorkspace();
        var path = workspace.GetPath(formatId == "legacy-cscd" ? "catalog.cscd" : "catalog.scd");
        var formats = new FileFormatManager([new LegacyScdPlugin(), new LegacyCscdPlugin()]);
        await formats.GetWriterForFormat(formatId).WriteAsync(path, new CatalogItemCollection(records));
        var catalog = await CatalogFileImport.ReadAsync(await formats.ReadCatalog(path, formatId), CancellationToken.None);

        var documents = CatalogImport.ExtractCatalogEntriesForFormat(catalog, formatId, () => { });

        var upper = Assert.Single(documents, entry => entry.Name == "Folder");
        var lower = Assert.Single(documents, entry => entry.Name == "folder");
        Assert.NotEqual(upper.Id, lower.Id);
        Assert.Equal(upper.Id, Assert.Single(documents, entry => entry.Name == "z.txt").ParentId);
        Assert.Equal(lower.Id, Assert.Single(documents, entry => entry.Name == "a.txt").ParentId);

        using var viewModel = MainWindowViewModel.CreateForInMemoryCatalog(documents);
        Assert.Contains(viewModel.TreeNodes, node => node.Key == upper.Id);
        Assert.Contains(viewModel.TreeNodes, node => node.Key == lower.Id);
    }

    private static async Task<IReadOnlyList<CatalogDocument>> ReadLegacyAsync(string path)
    {
        const string formatId = "legacy-scd";
        var manager = new FileFormatManager([new LegacyScdPlugin()]);
        var payload = await CatalogFileImport.ReadAsync(await manager.ReadCatalog(path, formatId), System.Threading.CancellationToken.None);
        return CatalogImport.ExtractCatalogEntriesForFormat(payload, formatId, () => { });
    }

    [Theory]
    [InlineData("binary-sample.scd")]
    [InlineData("text-sample.scd")]
    public async Task Import_PersistsLegacyTrees(string file)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Fixtures", file);
        var documents = await ReadLegacyAsync(path);
        Assert.Equal(4, documents.Count);
        Assert.Equal(CatalogDocumentType.Media, documents.Single(entry => entry.Name == "[Disk]").Type);
        Assert.Null(documents.Single(entry => entry.Name == "[Disk]").ParentId);
        Assert.Equal(CatalogDocumentType.Folder, documents.Single(entry => entry.Name == "Empty").Type);
        var folder = documents.Single(entry => entry.Name == "Folder [2023]");
        var leaf = documents.Single(entry => entry.Name == "Readme.txt");
        Assert.Equal(folder.Id, leaf.ParentId);
        Assert.Equal(1536L, leaf.Size);
        Assert.Equal(CatalogDocumentType.File, leaf.Type);
        Persist(documents);
    }

    [Fact]
    public async Task LegacyImportPreservesCaseSensitiveHttpsPathsUnderOneHost()
    {
        const string catalog = """
                               https://example.com/Archive/Report.pdf
                               https://example.com/archive/report.pdf
                               https://example.com/archive/summary.pdf
                               https://EXAMPLE.COM/archive/summary.pdf
                               """;
        using var workspace = new TestWorkspace();
        var documents = await ReadLegacyAsync(workspace.CreateFile("legacy.scd", catalog));
        var host = Assert.Single(documents, entry => entry.Type == CatalogDocumentType.NetworkFolder);
        Assert.Equal("example.com", host.Name);
        Assert.Null(host.ParentId);
        var resources = documents.Where(entry => entry.Type == CatalogDocumentType.NetworkResource).ToArray();
        Assert.Equal(3, resources.Length);
        Assert.All(resources, entry => Assert.Equal(host.Id, entry.ParentId));
        Assert.Contains(resources, entry => entry.Name == "https://example.com/Archive/Report.pdf");
        Assert.Contains(resources, entry => entry.Name == "https://example.com/archive/report.pdf");
        Assert.Contains(resources, entry => entry.Name.EndsWith("/archive/summary.pdf", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Import_JsonConversionPreservesLegacyPathEntries()
    {
        using var workspace = new TestWorkspace();
        var source = Path.Combine(AppContext.BaseDirectory, "Fixtures", "text-sample.scd");
        var target = workspace.GetPath("converted.json");
        var legacy = await ReadLegacyAsync(source);
        await WriteExportedJsonAsync(target, legacy);
        await using var converted = File.OpenRead(target);
        var payload = await CatalogImportTests.ReadExportedJsonPayloadAsync(converted);

        Assert.Equal(
            legacy.Select(entry => (entry.Id, entry.ParentId, entry.Name, entry.Type, entry.Size)),
            Extract(payload).Select(entry => (entry.Id, entry.ParentId, entry.Name, entry.Type, entry.Size)));
    }

    [Fact]
    public void Import_PersistsLongUnicodePathsAndUrlsWithStableDistinctIds()
    {
        var segment = new string('字', 300);
        var catalog = new LegacyScdCatalog();
        catalog.Entries.Add(new LegacyScdEntry { Path = $"[Disk]\\{segment}\\{segment}\\File.txt", SizeBytes = 123 });
        catalog.Entries.Add(new LegacyScdEntry { Path = $"[Disk]\\{segment}\\{segment}\\Other.txt", SizeBytes = 456 });
        catalog.Entries.Add(new LegacyScdEntry { Path = "https://example.com/" + segment, SizeBytes = 789 });
        var documents = Extract(catalog);
        var host = Assert.Single(documents, entry => entry.Type == CatalogDocumentType.NetworkFolder);
        Assert.Null(host.ParentId);
        Assert.Equal(GeneratedRootId("example.com"), host.Id);
        Assert.Equal(documents.Count, documents.Select(entry => entry.Id).Distinct().Count());
        Assert.All(documents, entry => Assert.InRange(Encoding.UTF8.GetByteCount(entry.Id), 1, 240));
        Assert.Equal(documents.Select(entry => entry.Id), Extract(catalog).Select(entry => entry.Id));
        Assert.All(documents.Where(entry => entry.ParentId is not null), entry => Assert.Contains(documents, parent => parent.Id == entry.ParentId));
        Persist(documents);
    }

    [Fact]
    public void Import_DuplicateFolderTitlesNavigateByIdWithinTheirParent()
    {
        var catalog = new LegacyScdCatalog();
        catalog.Entries.Add(new LegacyScdEntry { Path = @"[Disk A]\disk1", IsDirectory = true });
        catalog.Entries.Add(new LegacyScdEntry { Path = @"[Disk B]\disk1", IsDirectory = true });
        catalog.Entries.Add(new LegacyScdEntry { Path = @"[Disk C]\DISK1", IsDirectory = true });
        var documents = Extract(catalog);
        var vm = MainWindowViewModel.CreateForInMemoryCatalog(documents);
        foreach (var folder in documents.Where(entry => entry.Name.Equals("disk1", StringComparison.OrdinalIgnoreCase)))
        {
            var diskNode = vm.TreeNodes.Single(node => node.Key == folder.ParentId);
            vm.SelectedTreeNode = diskNode;
            vm.SelectedBrowserItem = vm.BrowserItems.Single(item => item.Id == folder.Id);
            vm.NavigateToFolderCommand.Execute(null);
            Assert.Equal(folder.Id, vm.SelectedTreeNode!.Key);
        }
        Persist(documents);
    }
}
