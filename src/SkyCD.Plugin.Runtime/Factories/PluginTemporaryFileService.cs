using System;
using System.IO;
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
