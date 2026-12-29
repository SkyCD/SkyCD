using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Linq;
using System.Threading.Tasks;
using SkyCD.Core.Plugins.Runtime.FileFormats;
using SkyCD.SDK.FileFormats;
using SkyCD.SDK.FileFormats.Writing;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.Database.Catalog.Items;
using SkyCD.TestFixtures;
using SkyCD.Plugin.Runtime.Managers;
using Xunit;

namespace SkyCD.App.Tests;

public sealed class FileFormatWriterRoutingTests
{
    [Fact]
    public async Task SharedReaderMakesBothWritersRewritableAndSelectedWriterReceivesTheSave()
    {
        var readerWriter = LegacyAscdReaderFixture.CreateReader();
        var alternative = new MarkerWriter();
        var manager = new FileFormatManager([alternative, readerWriter]);
        using var workspace = new SkyCD.TestSupport.TestWorkspace();
        var output = workspace.GetPath("catalog.ascd");

        Assert.Empty(new FileFormatManager([alternative]).GetRewritableFormats());
        Assert.Equal(["advanced-skycd", "fixture-alternate"],
            manager.GetRewritableFormats().Select(format => format.FormatId));
        Assert.Equal("advanced-skycd", manager.ResolveFormatId(null, output, forWrite: true));

        await manager.WriteCatalogFileAsync("fixture-alternate", output,
            new CatalogItemCollection([new CatalogItem("row", "File.txt", CatalogItemKind.File)]));

        Assert.Equal("File.txt", await File.ReadAllTextAsync(output));
    }

    private sealed class MarkerWriter : IFileWriterCapability
    {
        public FileFormatDescriptor SupportedFormat =>
            new("fixture-alternate", "Fixture alternate", [".ascd"], [], false, true);

        public async Task<long> WriteAsync(string destinationPath, ICatalog catalog, CancellationToken cancellationToken)
        {
            var records = catalog.Items.GetAll(cancellationToken);
            var record = await records.SingleAsync(cancellationToken);
            await File.WriteAllTextAsync(destinationPath, record.Name, cancellationToken);
            return new FileInfo(destinationPath).Length;
        }
    }

}
