using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace SkyCD.Presentation.MediaCache;

internal sealed class TemporaryMetadataSource(string path, string directory, string contentType) : IDisposable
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

        string? directory = null;
        string? path = null;
        var completed = false;
        try
        {
            await using (var source = await open(cancellationToken).ConfigureAwait(false))
            {
                downloading();
                directory = Directory.CreateTempSubdirectory("skycd-inspection-").FullName;
                path = System.IO.Path.Combine(directory, fileName);
                await using var target = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                    bufferSize: 64 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);
                await source.CopyToAsync(target, cancellationToken).ConfigureAwait(false);
            }

            completed = true;
            return new TemporaryMetadataSource(path, directory, contentType);
        }
        finally
        {
            if (!completed && directory is not null)
            {
                Delete(path, directory);
            }
        }
    }

    public void Dispose() => Delete(Path, directory);

    private static void Delete(string? path, string directory)
    {
        try
        {
            if (path is not null)
            {
                File.Delete(path);
            }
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
