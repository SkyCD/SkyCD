using System;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using SkyCD.Documents;
using SkyCD.Documents.Enum;
using SkyCD.Plugin.FileFormat.LegacySkyCD;
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.SDK.Capabilities.FileFormats;
using SkyCD.TestSupport;
using SkyCD.UI.Localization;
using Xunit;

namespace SkyCD.App.Tests;

public sealed class LegacyPathCaseCollisionTests
{
    private const string CaseLoss = "Paths merged on reopen because their capitalization differs";

    [Theory]
    [InlineData("legacy-scd", ".scd")]
    [InlineData("legacy-cscd", ".cscd")]
    [InlineData("legacy-scd-binary", ".scd")]
    public async Task LegacySaveAsExplainsCaseCollisionBeforeReplacingTheTarget(string formatId, string extension)
    {
        using var workspace = new TestWorkspace();
        var target = workspace.CreateFile("catalog" + extension, "unchanged");
        var formats = new FileFormatManager([new LegacyScdPlugin(), new LegacyCscdPlugin(), new LegacyScdBinaryPlugin()]);
        var saver = new CatalogSaveService(formats);
        CatalogDocument[] documents =
        [
            new() { Id = "mixed", Name = "Readme.txt", Size = 24 },
            new() { Id = "upper", Name = "README.txt", Size = 24 }
        ];
        CatalogSavePreview? preview = null;
        Assert.False(await saver.SaveAsync(target, documents, [], loss =>
        {
            preview = loss;
            return Task.FromResult(false);
        }, selectedFormatId: formatId));

        Assert.Equal("unchanged", File.ReadAllText(target));
        Assert.NotNull(preview);
        var item = Assert.Single(preview.Items, candidate => candidate.Name == CaseLoss);
        Assert.Equal(FileFormatDataLossCategories.Entries, item.Category);
        Assert.Equal(2, item.AffectedCount);
        Assert.Equal("Readme.txt / README.txt", item.Sample);

        Assert.True(await saver.SaveAsync(target, documents, [], _ => Task.FromResult(true),
            selectedFormatId: formatId));
        var entries = await new CatalogLoadService(formats).LoadAsync(target,
            (payload, _) => CatalogImportTests.Extract(payload!), new Progress<int>(_ => { }));
        var remaining = Assert.Single(entries, entry => entry.Type == CatalogDocumentType.File);
        Assert.True(remaining.Name.Equals("Readme.txt", StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData("legacy-scd", ".scd")]
    [InlineData("legacy-cscd", ".cscd")]
    [InlineData("legacy-scd-binary", ".scd")]
    public async Task LegacySaveAsAndDesktopImportDoNotFoldHttpsResourcePaths(string formatId, string extension)
    {
        using var workspace = new TestWorkspace();
        var target = workspace.GetPath("catalog" + extension);
        var formats = new FileFormatManager([new LegacyScdPlugin(), new LegacyCscdPlugin(), new LegacyScdBinaryPlugin()]);
        const string mixed = "https://example.com/Readme";
        const string upper = "https://example.com/README";
        CatalogDocument[] documents =
        [
            new() { Id = "mixed", Name = mixed, Size = 24 },
            new() { Id = "upper", Name = upper, Size = 24 }
        ];
        Assert.True(await new CatalogSaveService(formats).SaveAsync(target, documents, [], preview =>
        {
            Assert.DoesNotContain(preview.Items, item => item.Name == CaseLoss);
            return Task.FromResult(true);
        }, selectedFormatId: formatId));

        var entries = await new CatalogLoadService(formats).LoadAsync(target,
            (payload, _) => CatalogImportTests.Extract(payload!), new Progress<int>(_ => { }));
        Assert.Contains(entries, entry => entry.Type == CatalogDocumentType.NetworkResource && entry.Name == mixed);
        Assert.Contains(entries, entry => entry.Type == CatalogDocumentType.NetworkResource && entry.Name == upper);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LegacySaveAsAssessesBinaryDecodedParentAndLeafNames(bool sizeShapedLeaf)
    {
        using var workspace = new TestWorkspace();
        var target = workspace.GetPath("catalog.scd");
        var formats = new FileFormatManager([new LegacyScdPlugin(), new LegacyScdBinaryPlugin()]);
        CatalogDocument[] documents = sizeShapedLeaf
            ? [
                new() { Id = "ambiguous", Name = "[1MB] README.txt", Type = CatalogDocumentType.Folder },
                new() { Id = "file", Name = "Readme.txt", Size = 24 }
            ]
            : [
                new() { Id = "archive", Name = "Games", Size = 24 },
                new() { Id = "child", Name = "A.txt", ParentId = "archive", Size = 24 },
                new() { Id = "folder", Name = "games", Type = CatalogDocumentType.Folder },
                new() { Id = "other", Name = "B.txt", ParentId = "folder", Size = 24 }
            ];
        Assert.True(await new CatalogSaveService(formats).SaveAsync(target, documents, [], preview =>
        {
            if (sizeShapedLeaf)
            {
                Assert.Equal(2, Assert.Single(preview.Items, item => item.Name == CaseLoss).AffectedCount);
            }
            else
            {
                Assert.DoesNotContain(preview.Items, item => item.Name == CaseLoss);
            }

            return Task.FromResult(true);
        }, selectedFormatId: "legacy-scd-binary"));

        var entries = await new CatalogLoadService(formats).LoadAsync(target,
            (payload, _) => CatalogImportTests.Extract(payload!), new Progress<int>(_ => { }));
        if (sizeShapedLeaf)
        {
            Assert.Single(entries, entry => entry.Type == CatalogDocumentType.File);
        }
        else
        {
            var archive = Assert.Single(entries, entry => entry.Name.StartsWith("[24", StringComparison.Ordinal));
            var folder = Assert.Single(entries, entry => entry.Name == "games");
            Assert.Contains(entries, entry => entry.Name == "A.txt" && entry.ParentId == archive.Id);
            Assert.Contains(entries, entry => entry.Name == "B.txt" && entry.ParentId == folder.Id);
        }
    }

    [Theory]
    [InlineData("en", CaseLoss)]
    [InlineData("lt", "Atveriant sujungiami keliai, kurie skiriasi didžiosiomis ir mažosiomis raidėmis")]
    public void LegacyCaseCollisionLabelIsTranslated(string culture, string expected) =>
        Assert.Equal(expected, LocalizationService.Current.Get(UiKeys.DataLossFieldLegacyPathCaseCollision,
            CultureInfo.GetCultureInfo(culture)));
}
