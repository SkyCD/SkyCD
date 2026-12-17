using SkyCD.SDK.Services;
using System.Collections.Generic;
using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Plugin.Runtime.Exceptions;
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.SDK.Capabilities.FileFormats;
using SkyCD.TestSupport;
using Xunit;

namespace SkyCD.App.Tests;

public sealed class AtomicFileFormatWriteTests
{
    [Fact]
    public async Task Write_PreservesExistingDestinationWhenSerializationFails()
    {
        using var workspace = new TestWorkspace();
        var directory = workspace.Root;
        var path = Path.Combine(directory, "existing.fixture");
        await File.WriteAllTextAsync(path, "original");
        var manager = new FileFormatManager([new FailingWriter()]);
        await Assert.ThrowsAsync<FileFormatWriteFailedException>(() => manager.WriteCatalogFileAsync("fail", path, new CatalogRecordCollection([])));
        Assert.Equal("original", await File.ReadAllTextAsync(path));
        Assert.Single(Directory.GetFileSystemEntries(directory));
    }

    private sealed class FailingWriter : IFileWriter
    {
        public FileFormatDescriptor SupportedFormat => new("fail", "Failing", [".fixture"], [], false, true);

        public async Task<long> WriteAsync(string destinationPath, ICatalogReadRepository catalog,
            IReadOnlyDictionary<string, object?>? metadata, CancellationToken cancellationToken)
        {
            await using var target = new FileStream(destinationPath, FileMode.CreateNew);
            await target.WriteAsync(new byte[] { 1, 2, 3 }, cancellationToken);
            throw new FileFormatWriteFailedException("Provider unavailable");
        }
    }
}
