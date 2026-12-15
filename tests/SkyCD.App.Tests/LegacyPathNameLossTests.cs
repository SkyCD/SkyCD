using SkyCD.Core.Catalog;
using SkyCD.Presentation.Localization;
using SkyCD.Presentation.Catalog;
using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using SkyCD.Documents;
using SkyCD.Documents.Enum;
#if MARKETPLACE_CONFORMANCE
using SkyCD.Plugin.FileFormat.CompressedTextSkyCD;
#endif
#if MARKETPLACE_CONFORMANCE
using SkyCD.Plugin.FileFormat.LegacySkyCD;
#endif
using SkyCD.Plugin.Runtime.Exceptions;
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.SDK.Capabilities.FileFormats;
using SkyCD.TestSupport;
using SkyCD.UI.Localization;
using Xunit;

namespace SkyCD.App.Tests;

public sealed class LegacyPathNameLossTests
{
    private const string NameLoss = FileFormatDataLossFields.LegacyReservedPathSyntax;

#if MARKETPLACE_CONFORMANCE
    [Theory]
    [InlineData("legacy-scd", ".scd", 6)]
    [InlineData("legacy-cscd", ".cscd", 6)]
    [InlineData("legacy-scd-binary", ".scd", 4)]
    public async Task SaveAs_ExplainsLegacyPathChangesBeforeReplacingDestination(
        string formatId, string extension, int affectedCount)
    {
        using var workspace = new TestWorkspace();
        var destination = workspace.CreateFile("catalog" + extension, "unchanged");
        var formats = new FileFormatManager([new LegacyScdPlugin(), new LegacyCscdPlugin(), new LegacyScdBinaryPlugin()]);
        var saver = new CatalogSaveService(formats);
        CatalogDocument[] entries =
        [
            new() { Id = "slash", Name = @"Source\leaf.txt", Size = 24 },
            new() { Id = "forward", Name = "Paths/entry.txt", Size = 24 },
            new() { Id = "outer", Name = " Outer whitespace.txt ", Size = 24 },
            new() { Id = "line", Name = "inner\nline.txt", Size = 24 },
            new() { Id = "return", Name = "inner\rreturn.txt", Size = 24 },
            new() { Id = "folder", Name = "Folder\nSecond", Type = CatalogDocumentType.Folder },
            new() { Id = "safe", Name = "Résumé – file # 1.txt", Size = 24 }
        ];
        CatalogSavePreview? preview = null;
        var saved = await saver.SaveAsync(destination, entries, [], loss =>
        {
            preview = loss;
            return Task.FromResult(false);
        }, selectedFormatId: formatId);

        Assert.False(saved);
        Assert.Equal("unchanged", File.ReadAllText(destination));
        Assert.NotNull(preview);
        var item = Assert.Single(preview.Items, candidate => candidate.Name == NameLoss);
        Assert.Equal(FileFormatDataLossCategories.Entries, item.Category);
        Assert.Equal(affectedCount, item.AffectedCount);
        Assert.Equal("\"Source\\\\leaf.txt\"", item.Sample);

        Assert.True(await saver.SaveAsync(destination, entries, [], _ => Task.FromResult(true),
            selectedFormatId: formatId));
        var reopened = await new CatalogLoadService(formats).LoadAsync(destination,
            (payload, _) => CatalogImportTests.Extract(payload!), new Progress<int>(_ => { }));
        var names = reopened.Select(entry => entry.Name).ToArray();
        Assert.Contains("leaf.txt", names);
        Assert.Contains("entry.txt", names);
        Assert.Contains("Outer whitespace.txt", names);
        Assert.Contains(entries[6].Name, names);
        Assert.DoesNotContain(entries[3].Name, names);
        if (formatId == "legacy-scd-binary")
        {
            Assert.Contains(entries[4].Name, names);
            Assert.Contains(entries[5].Name, names);
        }
        else
        {
            Assert.DoesNotContain(entries[4].Name, names);
            Assert.DoesNotContain(entries[5].Name, names);
        }
    }

    [Theory]
    [InlineData("legacy-scd")]
    [InlineData("legacy-scd-binary")]
    public async Task SaveAs_RejectsEmbeddedNulWithoutReplacingDestination(string formatId)
    {
        using var workspace = new TestWorkspace();
        var destination = workspace.CreateFile("catalog.scd", "unchanged");
        var formats = new FileFormatManager([new LegacyScdPlugin(), new LegacyScdBinaryPlugin()]);
        var saver = new CatalogSaveService(formats);
        CatalogDocument[] entries = [new() { Id = "entry", Name = "bad\0name.txt", Size = 24 }];

        var failure = await Assert.ThrowsAnyAsync<IOException>(() =>
            saver.SaveAsync(destination, entries, [], _ => Task.FromResult(true), selectedFormatId: formatId));

        Assert.Contains("NUL character", failure.Message);
        Assert.Equal("unchanged", File.ReadAllText(destination));
        Assert.Equal([destination], Directory.GetFileSystemEntries(workspace.Root));
    }

    [Fact]
    public async Task Cscd_ReopensAnEmbeddedNulThroughDesktopImport()
    {
        using var workspace = new TestWorkspace();
        var path = workspace.GetPath("catalog.cscd");
        var formats = new FileFormatManager([new LegacyCscdPlugin()]);
        CatalogDocument[] entries = [new() { Id = "entry", Name = "bad\0name.txt", Size = 24 }];

        Assert.True(await new CatalogSaveService(formats).SaveAsync(path, entries, [],
            _ => Task.FromResult(true), selectedFormatId: "legacy-cscd"));
        var reopened = await new CatalogLoadService(formats).LoadAsync(path,
            (payload, _) => CatalogImportTests.Extract(payload!), new Progress<int>(_ => { }));

        Assert.Contains(reopened, entry => entry.Name == "bad\0name.txt");
    }

#endif
    [Theory]
    [InlineData("en", "Entry names changed by legacy path syntax")]
    [InlineData("lt", "Įrašų pavadinimai, kuriuos pakeis senojo formato kelio sintaksė")]
    public void LegacyPathLossLabelIsTranslated(string culture, string expected) =>
        Assert.Equal(expected, LocalizationService.Current.Get(AppUiKeys.DataLossFieldLegacyPathNames,
            CultureInfo.GetCultureInfo(culture)));
}
