using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Services;

namespace SkyCD.Plugin.Runtime.Factories;

internal sealed class PluginTemporaryFileService : IPluginTemporaryFileService
{
    internal static PluginTemporaryFileService Instance { get; } = new();

    public IPluginTemporaryFileLease Create(string fileName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        if (fileName is "." or ".." || fileName.Contains('/') || fileName.Contains('\\') ||
            fileName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            throw new ArgumentException("A single file name is required.", nameof(fileName));
        }

        var directory = Directory.CreateTempSubdirectory("skycd-plugin-");
        return new TemporaryFile(directory, fileName);
    }

    public async Task<IPluginTemporaryFileLease> CopyFromAsync(
        Stream source, string fileName, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        cancellationToken.ThrowIfCancellationRequested();

        var lease = Create(fileName);
        try
        {
            await using var target = new FileStream(lease.Path, FileMode.CreateNew, FileAccess.Write,
                FileShare.None, bufferSize: 81920, FileOptions.Asynchronous | FileOptions.SequentialScan);
            await source.CopyToAsync(target, cancellationToken).ConfigureAwait(false);
            return lease;
        }
        catch
        {
            lease.Dispose();
            throw;
        }
    }

    private sealed class TemporaryFile(DirectoryInfo directory, string fileName) : IPluginTemporaryFileLease
    {
        public string Path { get; } = System.IO.Path.Combine(directory.FullName, fileName);

        public void Dispose()
        {
            try
            {
                directory.Delete(recursive: true);
            }
            catch (DirectoryNotFoundException)
            {
                // A previous disposal or the caller already removed the directory.
            }
        }
    }
}
