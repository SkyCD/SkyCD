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
using SkyCD.Plugin.FileFormat.LegacySkyCD;
#endif
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.SDK.Capabilities.FileFormats;
using SkyCD.TestSupport;
using SkyCD.UI.Localization;
using Xunit;

namespace SkyCD.App.Tests;

public sealed class BinaryScdNameLossTests
{
    private const string FormatId = "legacy-scd-binary";
    private const string NameLoss = FileFormatDataLossFields.Windows1252Names;

#if MARKETPLACE_CONFORMANCE
    [Fact]
    public async Task SaveAs_BinaryScdWarnsAboutEachChangedNameAndLeavesDeclinedTargetUntouched()
    {
        using var workspace = new TestWorkspace();
        var target = workspace.CreateFile("catalog.scd", "unchanged");
        var formats = new FileFormatManager([new LegacyScdPlugin(), new LegacyScdBinaryPlugin()]);
        var saver = new CatalogSaveService(formats);
        CatalogDocument[] entries =
        [
            new() { Id = "lt", Name = "Čia.txt", Size = 24 },
            new() { Id = "emoji", Name = "Music 🎵.txt", Size = 24 },
            new() { Id = "ansi", Name = "Résumé €.txt", Size = 24 }
        ];
        CatalogSavePreview? preview = null;

        var saved = await saver.SaveAsync(target, entries, [], loss =>
        {
            preview = loss;
            return Task.FromResult(false);
        }, selectedFormatId: FormatId);

        Assert.False(saved);
        Assert.Equal("unchanged", File.ReadAllText(target));
        Assert.NotNull(preview);
        var item = Assert.Single(preview.Items, candidate => candidate.Name == NameLoss);
        Assert.Equal(FileFormatDataLossCategories.Entries, item.Category);
        Assert.Equal(2, item.AffectedCount);
        Assert.StartsWith(entries[0].Name + " → ", item.Sample);

        Assert.True(await saver.SaveAsync(target, entries, [], _ => Task.FromResult(true),
            selectedFormatId: FormatId));
        var reopened = await new CatalogLoadService(formats).LoadAsync(target,
            (payload, _) => CatalogImportTests.Extract(payload!), new Progress<int>(_ => { }));
        var paths = reopened.Where(entry => entry.Type == CatalogDocumentType.File)
            .Select(entry => entry.Name).ToArray();
        Assert.Equal(3, paths.Length);
        Assert.DoesNotContain(entries[0].Name, paths);
        Assert.DoesNotContain(entries[1].Name, paths);
        Assert.Contains(entries[2].Name, paths);
        Assert.Contains(item.Sample![(entries[0].Name.Length + " → ".Length)..], paths);

        var textPath = workspace.GetPath("catalog-text.scd");
        Assert.True(await saver.SaveAsync(textPath, entries, [], loss =>
        {
            Assert.DoesNotContain(loss.Items, candidate => candidate.Name == NameLoss);
            return Task.FromResult(true);
        }, selectedFormatId: "legacy-scd"));
    }

#endif
    [Theory]
    [InlineData("en", "Entry names changed by Windows-1252 encoding")]
    [InlineData("lt", "Įrašų pavadinimai, kuriuos pakeis „Windows-1252“ koduotė")]
    public void BinaryNameLossLabelIsTranslated(string culture, string expected) =>
        Assert.Equal(expected, LocalizationService.Current.Get(AppUiKeys.DataLossFieldWindows1252Names,
            CultureInfo.GetCultureInfo(culture)));
}
