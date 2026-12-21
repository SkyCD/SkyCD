using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

using FsDirectory = SkyCD.IO.FileSystem.Directory;
using FsFile = SkyCD.IO.FileSystem.File;
using TemporaryDirectory = SkyCD.IO.FileSystem.TemporaryDirectory;

namespace SkyCD.Presentation.MediaCache;

internal sealed class TemporaryMetadataSource(string path, TemporaryDirectory directory, string contentType) : IDisposable
{
    internal string Path { get; } = path;
    internal string ContentType { get; } = contentType;

    internal static async Task<TemporaryMetadataSource?> DownloadAsync(string name, string contentType,
        Func<CancellationToken, Task<Stream>> open, Action downloading, CancellationToken cancellationToken)
    {
        var fileName = System.IO.Path.GetFileName(name);
        if (string.IsNullOrWhiteSpace(fileName) || fileName is "." or "..")
        {
            return null;
        }

        TemporaryDirectory? directory = null;
        string? path = null;
        var completed = false;
        try
        {
            await using (var source = await open(cancellationToken).ConfigureAwait(false))
            {
                downloading();
                directory = FsDirectory.CreateTempDirectory("skycd-inspection-");
                path = System.IO.Path.Combine(directory.Path, fileName);
                var file = await FsFile.CopyToTempFileAsync(source, path, cancellationToken).ConfigureAwait(false);
                await file.Stream.DisposeAsync().ConfigureAwait(false);
            }

            completed = true;
            return new TemporaryMetadataSource(path, directory, contentType);
        }
        finally
        {
            if (!completed)
            {
                directory?.Dispose();
            }
        }
    }

    public void Dispose() => directory.Dispose();
}
