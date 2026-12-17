using SkyCD.SDK.Services;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Linq;
using System.Threading.Tasks;
using SkyCD.SDK.Capabilities.FileFormats;
#if MARKETPLACE_CONFORMANCE
using SkyCD.Plugin.FileFormat.LegacySkyCD;
#endif
using SkyCD.TestFixtures;
using SkyCD.Plugin.Runtime.Managers;
using Xunit;
using SkyCD.SDK.Capabilities.Catalog;

namespace SkyCD.LegacyFormats.Tests;

public sealed class LegacyScdBinaryFormatRoutingTests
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
        Assert.Equal(["legacy-ascd", "fixture-alternate"],
            manager.GetRewritableFormats().Select(format => format.FormatId));
        Assert.Equal("legacy-ascd", manager.ResolveFormatId(null, output, forWrite: true));

        await manager.WriteCatalogFileAsync("fixture-alternate", output,
            new CatalogRecordCollection([new CatalogRecord("row", "File.txt", CatalogRecordKind.File)]));

        Assert.Equal("File.txt", await File.ReadAllTextAsync(output));
    }

    private sealed class MarkerWriter : IFileWriter
    {
        public FileFormatDescriptor SupportedFormat =>
            new("fixture-alternate", "Fixture alternate", [".ascd"], [], false, true);

        public async Task<long> WriteAsync(string destinationPath, ICatalogReadRepository catalog,
            IReadOnlyDictionary<string, object?>? metadata, CancellationToken cancellationToken)
        {
            var records = catalog.ReadDocumentsAsync(cancellationToken);
            var record = await records.SingleAsync(cancellationToken);
            await File.WriteAllTextAsync(destinationPath, record.Name, cancellationToken);
            return new FileInfo(destinationPath).Length;
        }
    }

#if MARKETPLACE_CONFORMANCE
    [Fact]
    public void RewritableFormats_RequiresTheSharedReaderAndKeepsTextScdAsTheDefault()
    {
        var binary = new LegacyScdBinaryPlugin();
        var manager = new FileFormatManager([binary, new LegacyScdPlugin()]);

        Assert.Empty(new FileFormatManager([binary]).GetRewritableFormats());
        Assert.Equal(["legacy-scd", "legacy-scd-binary"],
            manager.GetRewritableFormats().Select(format => format.FormatId));
        Assert.Equal("legacy-scd", manager.ResolveFormatId(null, "catalog.scd", forWrite: true));
    }

    [Fact]
    public async Task SaveFormats_ExposeTextAndBinaryScdChoices_AndRouteTheSelectedBinaryFormat()
    {
        var manager = new FileFormatManager([new LegacyScdPlugin(), new LegacyScdBinaryPlugin()]);
        var formats = manager.GetSaveFormats();
        Assert.Equal(["legacy-scd-binary", "legacy-scd"], formats.Select(format => format.FormatId).ToArray());

        var directory = Directory.CreateTempSubdirectory("skycd-binary-test-");
        try
        {
            var path = Path.Combine(directory.FullName, "catalog.scd");
            var entry = new CatalogRecord("", "File.txt", CatalogRecordKind.File) { Path = @"[Disk]\File.txt", Size = 1 };
            await manager.WriteCatalogFileAsync("legacy-scd-binary", path, new[] { entry }.ToAsyncEnumerable());
            Assert.Equal("# SkyCD File", System.Text.Encoding.ASCII.GetString(await File.ReadAllBytesAsync(path), 0, 12));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }
#endif
}
