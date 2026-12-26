using System.Collections.Generic;
using SkyCD.Core.Catalog.FileFormats;
using SkyCD.Core.Plugins.Runtime.FileFormats;
using static SkyCD.App.Tests.DataLossFixture;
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
using SkyCD.SDK.FileFormats.DataLoss;
using SkyCD.TestSupport;
using SkyCD.UI.Localization;
using Xunit;

namespace SkyCD.App.Tests;

public sealed class BinaryScdNameLossTests
{
    private const string FormatId = "legacy-scd-binary";
    private const string NameLoss = "plugins.fileformat.legacyskycd.data_loss.binary_name_encoding";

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

        var saved = await saver.SaveAsync(target, entries, new FileFormatDataLossCollection(), loss =>
        {
            preview = loss;
            return Task.FromResult(false);
        }, selectedFormatId: FormatId);

        Assert.False(saved);
        Assert.Equal("unchanged", File.ReadAllText(target));
        Assert.NotNull(preview);
        Assert.Equal(2, preview.Items[NameLoss]);

        Assert.True(await saver.SaveAsync(target, entries, new FileFormatDataLossCollection(), _ => Task.FromResult(true),
            selectedFormatId: FormatId));
        var reopened = await new CatalogLoadService(formats).LoadAsync(target,
            (payload, _) => CatalogImportTests.Extract(payload!), new Progress<int>(_ => { }));
        var paths = reopened.Where(entry => entry.Type == CatalogDocumentType.File)
            .Select(entry => entry.Name).ToArray();
        Assert.Equal(3, paths.Length);
        Assert.DoesNotContain(entries[0].Name, paths);
        Assert.DoesNotContain(entries[1].Name, paths);
        Assert.Contains(entries[2].Name, paths);

        var textPath = workspace.GetPath("catalog-text.scd");
        Assert.True(await saver.SaveAsync(textPath, entries, new FileFormatDataLossCollection(), loss =>
        {
            Assert.Equal(0, loss.Items.CustomReasonCounts.GetValueOrDefault(NameLoss));
            return Task.FromResult(true);
        }, selectedFormatId: "legacy-scd"));
    }

#endif
}
