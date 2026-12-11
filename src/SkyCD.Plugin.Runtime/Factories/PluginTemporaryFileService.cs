using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Services;
using Zio;
using Zio.FileSystems;

namespace SkyCD.Plugin.Runtime.Factories;

internal sealed class PluginTemporaryFileService : IPluginTemporaryFileService
{
    internal static PluginTemporaryFileService Instance { get; } = new();

    public IPluginTemporaryFileLease Create(string fileName)
    {
        ValidateFileName(fileName);
        return new TemporaryFile(Directory.CreateTempSubdirectory("skycd-plugin-"), fileName);
    }

    public IPluginTemporaryDirectoryLease CreateDirectory(string? parentDirectory = null)
    {
        if (parentDirectory is null)
        {
            return new TemporaryDirectory(Directory.CreateTempSubdirectory("skycd-plugin-"));
        }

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
        return new TemporaryDirectory(directory);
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

    private static void ValidateFileName(string fileName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        if (fileName is "." or ".." || fileName.Contains('/') || fileName.Contains('\\') ||
            fileName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            throw new ArgumentException("A single file name is required.", nameof(fileName));
        }
    }

    private sealed class TemporaryDirectory : IPluginTemporaryDirectoryLease
    {
        private readonly DirectoryInfo directory;
        private readonly SubFileSystem fileSystem;

        public TemporaryDirectory(DirectoryInfo directory)
        {
            this.directory = directory;
            var physical = new PhysicalFileSystem();
            fileSystem = new SubFileSystem(physical, physical.ConvertPathFromInternal(directory.FullName));
        }

        public string Path => directory.FullName;

        public string GetFilePath(string relativePath) => fileSystem.ConvertPathToInternal(ToWorkspacePath(relativePath));

        public Stream CreateFile(string relativePath) =>
            fileSystem.OpenFile(ToWorkspacePath(relativePath), FileMode.CreateNew, FileAccess.Write, FileShare.None);

        public string CreateSubdirectory(string relativePath)
        {
            var path = ToWorkspacePath(relativePath);
            fileSystem.CreateDirectory(path);
            return fileSystem.ConvertPathToInternal(path);
        }

        public void Dispose()
        {
            fileSystem.Dispose();
            try
            {
                if (OperatingSystem.IsWindows() && directory.Exists)
                {
                    ClearReadOnlyFiles(directory);
                }

                directory.Delete(recursive: true);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // Extraction cleanup is best effort when a file is still held by another process.
            }
        }

        private static void ClearReadOnlyFiles(DirectoryInfo directory)
        {
            var options = new EnumerationOptions
            {
                RecurseSubdirectories = true,
                AttributesToSkip = FileAttributes.ReparsePoint
            };
            foreach (var file in directory.EnumerateFiles("*", options))
            {
                if (file.IsReadOnly)
                {
                    file.IsReadOnly = false;
                }
            }
        }

        private static UPath ToWorkspacePath(string relativePath)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(relativePath);
            var path = new UPath(relativePath);
            if (path.IsEmpty || path.IsAbsolute || System.IO.Path.IsPathRooted(relativePath) ||
                path.FullName is ".." || path.FullName?.StartsWith("../", StringComparison.Ordinal) == true)
            {
                throw new ArgumentException("A relative workspace path is required.", nameof(relativePath));
            }

            return UPath.Root / path;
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
