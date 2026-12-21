using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.IO.FileSystem.Exceptions;
using SkyCD.SDK.FileSystem.Temporary;

using FsDirectory = SkyCD.IO.FileSystem.Directory;
using FsFile = SkyCD.IO.FileSystem.File;
using FsTemporaryDirectory = SkyCD.IO.FileSystem.TemporaryDirectory;

namespace SkyCD.Plugin.Runtime.Factories;

internal sealed class PluginTemporaryFileService : ITemporaryFileService
{
    internal static PluginTemporaryFileService Instance { get; } = new();

    public ITemporaryFileLease Create(string fileName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        if (!FsFile.IsValidFileName(fileName))
        {
            throw new ArgumentException("A single file name is required.", nameof(fileName));
        }

        return new TemporaryFile(FsDirectory.CreateTempDirectory("skycd-plugin-"), fileName);
    }

    public ITemporaryDirectoryLease CreateDirectory(string? parentDirectory = null) =>
        new TemporaryDirectory(FsDirectory.CreateTempDirectory("skycd-plugin-", parentDirectory));

    public async Task<ITemporaryFileLease> CopyFromAsync(
        Stream source, string fileName, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        cancellationToken.ThrowIfCancellationRequested();

        var lease = Create(fileName);
        try
        {
            var file = await FsFile.CopyToTempFileAsync(source, lease.Path, cancellationToken).ConfigureAwait(false);
            // The SDK exposes a path for external readers. The directory lease still owns the file.
            await file.Stream.DisposeAsync().ConfigureAwait(false);
            return lease;
        }
        catch
        {
            lease.Dispose();
            throw;
        }
    }

    private sealed class TemporaryDirectory(FsTemporaryDirectory directory) : ITemporaryDirectoryLease
    {
        public string Path => directory.Path;

        public string GetFilePath(string relativePath) => Access(relativePath, directory.GetFilePath);

        public Stream CreateFile(string relativePath) => Access(relativePath, directory.CreateFile);

        public string CreateSubdirectory(string relativePath) => Access(relativePath, directory.CreateSubdirectory);

        public void Dispose() => directory.Dispose();

        private static T Access<T>(string relativePath, Func<string, T> operation)
        {
            try
            {
                return operation(relativePath);
            }
            catch (PathOutsideRootException exception)
            {
                throw new ArgumentException("A relative workspace path is required.", nameof(relativePath), exception);
            }
        }
    }

    private sealed class TemporaryFile(FsTemporaryDirectory directory, string fileName) : ITemporaryFileLease
    {
        // Create reserves a path, so plugins may create the destination themselves.
        public string Path { get; } = System.IO.Path.Combine(directory.Path, fileName);

        public void Dispose() => directory.Dispose();
    }
}
