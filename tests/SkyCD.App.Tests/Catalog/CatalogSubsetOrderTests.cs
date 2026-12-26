using SkyCD.Core.Plugins.Runtime.FileFormats;
using SkyCD.SDK.FileFormats.DataLoss;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using SkyCD.Documents;
using SkyCD.Documents.Enum;
using SkyCD.Plugin.Sample.CatalogFixture;
using SkyCD.Plugin.Runtime.Managers;

using SkyCD.TestSupport;
using Xunit;

namespace SkyCD.App.Tests;

public sealed class CatalogSubsetOrderTests
{
    [Fact]
    public async Task ExportPreservesRowOrderAndCatalogSplitOmitsExportFormats()
    {
        using var workspace = new TestWorkspace();
        CatalogDocument[] documents =
        [
            new() { Id = "30", Name = "Folder", Type = CatalogDocumentType.Folder },
            new() { Id = "2", ParentId = "30", Name = "Zulu" },
            new() { Id = "10", ParentId = "30", Name = "Alpha" }
        ];
        var plugin = new JsonWriterFixture();
        var formats = new FileFormatManager([plugin]);
        Assert.Empty(formats.GetRewritableFormats());

        const string catalogName = "catalog.json";
        var catalogPath = workspace.GetPath(catalogName);
        await new CatalogSaveService(formats).ExportAsync(catalogPath, plugin.SupportedFormat.FormatId, documents, new FileFormatDataLossCollection());
        var text = await File.ReadAllTextAsync(catalogPath);
        var firstName = documents.Single(document => document.Id == "2").Name;
        var secondName = documents.Single(document => document.Id == "10").Name;
        Assert.Contains(firstName, text);
        Assert.Contains(secondName, text);
        Assert.True(text.IndexOf(firstName, StringComparison.Ordinal) < text.IndexOf(secondName, StringComparison.Ordinal));
    }
}
