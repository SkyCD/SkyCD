using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Plugin.Runtime.Exceptions;
using SkyCD.Plugin.Runtime.Managers;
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
        await Assert.ThrowsAsync<FileFormatWriteFailedException>(() => manager.WriteFileAsync("fail", path, new object()));
        Assert.Equal("original", await File.ReadAllTextAsync(path));
        Assert.Single(Directory.GetFiles(directory));
    }

    private sealed class FailingWriter : IFileFormatPluginCapability
    {
        public FileFormatDescriptor SupportedFormat => new("fail", "Failing", [".fixture"], [], false, true);
        public Task<FileFormatReadResult> ReadAsync(FileFormatReadRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public async Task<FileFormatWriteResult> WriteAsync(FileFormatWriteRequest request, CancellationToken cancellationToken = default)
        {
            await request.Target.WriteAsync(new byte[] { 1, 2, 3 }, cancellationToken);
            return new FileFormatWriteResult { Success = false, Error = "Provider unavailable" };
        }
    }
}
