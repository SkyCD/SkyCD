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
        ValidateFileName(fileName);
        return new TemporaryFile(Directory.CreateTempSubdirectory("skycd-plugin-"), fileName);
    }

    public IPluginTemporaryFileLease CreateInDirectory(string fileName, string parentDirectory)
    {
        ValidateFileName(fileName);
        ArgumentException.ThrowIfNullOrWhiteSpace(parentDirectory);
        var parent = new DirectoryInfo(parentDirectory);
        if (!parent.Exists)
        {
            throw new DirectoryNotFoundException(parent.FullName);
        }

        var path = Path.Combine(parent.FullName, $"skycd-plugin-{Guid.NewGuid():N}");
        var directory = OperatingSystem.IsWindows()
            ? Directory.CreateDirectory(path)
            : Directory.CreateDirectory(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return new TemporaryFile(directory, fileName);
    }

    public IPluginTemporaryDirectoryLease CreateDirectory() =>
        new TemporaryDirectory(Directory.CreateTempSubdirectory("skycd-plugin-"));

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

    private static void ValidateFileName(string fileName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        if (fileName is "." or ".." || fileName.Contains('/') || fileName.Contains('\\') ||
            fileName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            throw new ArgumentException("A single file name is required.", nameof(fileName));
        }
    }

    private sealed class TemporaryDirectory(DirectoryInfo directory) : IPluginTemporaryDirectoryLease
    {
        public string Path => directory.FullName;

        public void Dispose()
        {
            try
            {
                directory.Delete(recursive: true);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // Extraction cleanup is best effort when a file is still held by another process.
            }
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
