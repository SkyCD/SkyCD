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
using SkyCD.Plugin.Sample.CatalogFixture;
using SkyCD.Documents;
using SkyCD.Documents.Enum;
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

}
