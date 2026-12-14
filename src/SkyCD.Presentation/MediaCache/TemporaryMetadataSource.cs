using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace SkyCD.Presentation.MediaCache;

internal sealed class TemporaryMetadataSource(string path, string directory, string contentType) : IDisposable
{
    internal string Path { get; } = path;
    internal string ContentType { get; } = contentType;

    internal static async Task<TemporaryMetadataSource?> DownloadAsync(string name,
        Func<Stream, CancellationToken, Task<string?>> copy, CancellationToken cancellationToken)
    {
        var fileName = System.IO.Path.GetFileName(name);
        if (string.IsNullOrWhiteSpace(fileName) || fileName is "." or "..")
        {
            return null;
        }

        var directory = Directory.CreateTempSubdirectory("skycd-inspection-").FullName;
        var path = System.IO.Path.Combine(directory, fileName);
        var completed = false;
        try
        {
            string? contentType;
            await using (var target = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                bufferSize: 64 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                contentType = await copy(target, cancellationToken).ConfigureAwait(false);
            }

            if (contentType is null)
            {
                return null;
            }

            completed = true;
            return new TemporaryMetadataSource(path, directory, contentType);
        }
        finally
        {
            if (!completed)
            {
                Delete(path, directory);
            }
        }
    }

    public void Dispose() => Delete(Path, directory);

    private static void Delete(string path, string directory)
    {
        try
        {
            File.Delete(path);
            Directory.Delete(directory);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
