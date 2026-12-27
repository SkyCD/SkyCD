using SkyCD.Core.Plugins.Runtime.FileFormats;
using SkyCD.Core.Plugins.Runtime.FileFormats.Exceptions;
using SkyCD.SDK.FileFormats.DataLoss;
using SkyCD.SDK.Database.Catalog;

using System.Collections.Generic;

using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.App.Views;
#if MARKETPLACE_CONFORMANCE
using SkyCD.Plugin.FileFormat.Csv.Export;
#endif
using SkyCD.Plugin.Sample.CatalogFixture;
using SkyCD.Documents;
using SkyCD.Documents.Enum;
#if MARKETPLACE_CONFORMANCE
using SkyCD.Plugin.FileFormat.LegacySkyCD;
#endif
using SkyCD.TestSupport;
using SkyCD.SDK.FileFormats;
using SkyCD.SDK.FileFormats.Writing;
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.Plugin.Runtime.Exceptions;
using SkyCD.Presentation.ViewModels;
using Xunit;
using SkyCD.TestFixtures;

namespace SkyCD.App.Tests;

public sealed class CatalogSavePickerTests
{
    [Fact]
    public void Create_BuildsThePickerFromTheManagerReturnedByTheReadinessGuard()
    {
        // Regression #1067: before any plugin sync the window holds the empty host-container manager.
        var hostContainerManager = new FileFormatManager([]);
        var syncedManager = new FileFormatManager(
        [
            new FakeWritablePlugin("zeta", "Zeta", ".z"),
            new FakeWritablePlugin("alpha", "Alpha", ".a", ".a2")
        ]);

        var readinessGuardInvoked = false;
        var options = CatalogSavePicker.Create(
            ensureFileFormatManager: () =>
            {
                readinessGuardInvoked = true;
                return syncedManager;
            },
            title: "Save catalog as",
            allFilesLabel: "All files", out _);

        Assert.True(readinessGuardInvoked);
        Assert.Empty(hostContainerManager.GetSaveFormats());
        Assert.NotNull(options);

        var fileTypes = options!.FileTypeChoices!.ToArray();
        Assert.Equal(["Alpha", "Zeta", "All files"], fileTypes.Select(type => type.Name));
        Assert.Equal(["*.a", "*.a2"], fileTypes[0].Patterns);
        Assert.Equal(["*.z"], fileTypes[1].Patterns);
        Assert.Equal(["*.*"], fileTypes[2].Patterns);
        Assert.Equal("catalog.a", options.SuggestedFileName);
        Assert.Equal("a", options.DefaultExtension);
    }

    [Fact]
    public void Create_ReturnsNull_WhenNoWritableFormatIsAvailable()
    {
        var options = CatalogSavePicker.Create(
            ensureFileFormatManager: () => new FileFormatManager([]),
            title: "Save catalog as",
            allFilesLabel: "All files", out _);

        Assert.Null(options);
    }

    [Fact]
    public void Create_SuggestsAnExtensionlessName_WhenNoWriterAdvertisesAnExtension()
    {
        var manager = new FileFormatManager([new FakeWritablePlugin("extensionless", "Extensionless")]);

        var options = CatalogSavePicker.Create(() => manager, "Save catalog as", null, out var formats);

        Assert.Single(formats);
        Assert.NotNull(options);
        Assert.Equal("catalog", options.SuggestedFileName);
        Assert.Null(options.DefaultExtension);
    }

    [Fact]
    public void Create_OmitsTheAllFilesEntry_WhenNoLabelIsGiven()
    {
        var options = CatalogSavePicker.Create(
            ensureFileFormatManager: () => new FileFormatManager([new FakeWritablePlugin("alpha", "Alpha", ".a")]),
            title: "Save catalog",
            allFilesLabel: null, out _);

        var fileTypes = Assert.Single(options!.FileTypeChoices!);
        Assert.Equal("Alpha", fileTypes.Name);
    }

#if MARKETPLACE_CONFORMANCE
    [Theory]
    [InlineData("legacy-scd", false)]
    [InlineData("legacy-scd-binary", true)]
    public async Task SaveAs_AndSubsequentSaveUseTheSelectedScdWriter(string formatId, bool binary)
    {
        var manager = new FileFormatManager([new LegacyScdPlugin(), new LegacyScdBinaryPlugin()]);
        var options = CatalogSavePicker.Create(() => manager, "Save catalog as", "All files", out var formats);
        Assert.NotNull(options);
        var index = formats.ToList().FindIndex(format => format.FormatId == formatId);
        var selectedFileType = options.FileTypeChoices!.ElementAt(index);
        var selectedFormatId = CatalogSavePicker.ResolveSelectedFormatId(options, formats, selectedFileType);
        Assert.Equal(formatId, selectedFormatId);
        Assert.Null(CatalogSavePicker.ResolveSelectedFormatId(options, formats, options.FileTypeChoices!.Last()));

        using var workspace = new TestWorkspace();
        var target = workspace.GetPath("Archive.scd");
        CatalogDocument[] documents =
        [
            new() { Id = "folder", Name = "Folder", Type = CatalogDocumentType.Folder },
            new() { Id = "file", ParentId = "folder", Name = "Track.mp3", Type = CatalogDocumentType.File, Size = 10 }
        ];
        documents[1].Properties["Dimensions"] = "4000 × 3000";
        string? assessedFormat = null;

        using var vm = MainWindowViewModel.CreateForInMemoryCatalog(documents);
        var service = new CatalogSaveService(manager);
        var savedFormatId = await service.SaveWithFormatAsync(target, documents, new FileFormatDataLossCollection(), preview =>
        {
            assessedFormat = preview.FormatDisplayName;
            return Task.FromResult(true);
        }, selectedFormatId: selectedFormatId);

        Assert.Equal(formatId, savedFormatId);
        Assert.Equal(formats[index].DisplayName, assessedFormat);
        vm.CompleteSaveCatalogAs(target, savedFormatId);
        var originalBytes = await File.ReadAllBytesAsync(target);
        Assert.Equal(binary, originalBytes.Take(14).SequenceEqual("# SkyCD File\r\n"u8.ToArray()));

        documents[1] = new CatalogDocument { Id = "file", ParentId = "folder", Name = "Updated.mp3", Type = CatalogDocumentType.File, Size = 10 };
        var subsequentFormatId = await service.SaveWithFormatAsync(vm.CurrentCatalogPath!, documents, new FileFormatDataLossCollection(),
            confirmLoss: null, selectedFormatId: vm.CurrentCatalogFormatId);
        Assert.Equal(formatId, subsequentFormatId);
        var updatedBytes = await File.ReadAllBytesAsync(target);
        Assert.Equal(binary, updatedBytes.Take(14).SequenceEqual("# SkyCD File\r\n"u8.ToArray()));
        Assert.False(originalBytes.SequenceEqual(updatedBytes));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SaveWithoutSpecificPickerType_RejectsAmbiguousExtension(bool allFilesSelected)
    {
        var manager = new FileFormatManager([new LegacyScdPlugin(), new LegacyScdBinaryPlugin()]);
        var options = CatalogSavePicker.Create(() => manager, "Save catalog as", "All files", out var formats);
        Assert.NotNull(options);
        var selectedFileType = allFilesSelected ? options.FileTypeChoices!.Last() : null;
        var selectedFormatId = CatalogSavePicker.ResolveSelectedFormatId(options, formats, selectedFileType);

        using var workspace = new TestWorkspace();
        var target = workspace.GetPath("Archive.scd");
        await File.WriteAllTextAsync(target, "Existing catalog");

        await Assert.ThrowsAsync<AmbiguousCatalogSaveFormatException>(() =>
            new CatalogSaveService(manager).SaveAsync(target, [], new SkyCD.SDK.FileFormats.DataLoss.FileFormatDataLossCollection(), confirmLoss: null,
                selectedFormatId: selectedFormatId));
        Assert.Equal("Existing catalog", await File.ReadAllTextAsync(target));
    }
#endif

    private sealed class FakeWritablePlugin(string formatId, string displayName, params string[] extensions)
        : IFileWriterCapability
    {
        public FileFormatDescriptor SupportedFormat => new(formatId, displayName, extensions, [], true, true);

        public async Task<long> WriteAsync(string destinationPath, ICatalog catalog, CancellationToken cancellationToken)
        {
            await using var target = new FileStream(destinationPath, FileMode.CreateNew);
            return target.Length;
        }
    }

#if MARKETPLACE_CONFORMANCE
    [Fact]
    public void Create_DefaultsToNativeCatalogAndKeepsStructuredFormatsInExport()
    {
        var manager = new FileFormatManager(
            [new CsvListExportPlugin(new TestTranslationRegistry()), new CsvCatalogPlugin(), new JsonWriterFixture(),
                LegacyAscdReaderFixture.CreateReader(), new LegacyScdPlugin()]);
        var options = CatalogSavePicker.Create(() => manager, "Save catalog", null, out var formats);

        Assert.Equal(["advanced-skycd", "legacy-scd"], formats.Select(format => format.FormatId));
        Assert.Equal(["*.ascd"], options!.FileTypeChoices![0].Patterns);
        Assert.Equal("catalog.ascd", options.SuggestedFileName);
        Assert.Equal(["skycd-csv", "skycd-csv-list", "skycd-json"],
            manager.GetExportFormats().Select(format => format.FormatId));
    }
#endif
}
