using System;
using System.IO;
using System.Threading.Tasks;

namespace SkyCD.Plugin.Feature.Split.Views;

internal static class SuggestedFolderLocator
{
    internal static async Task<T?> FindAsync<T>(string? path, Func<string, Task<T?>> resolve) where T : class
    {
        if (string.IsNullOrWhiteSpace(path)) return null;

        string? candidate;
        try
        {
            candidate = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path.Trim()));
        }
        catch (Exception exception) when (exception is ArgumentException or IOException or NotSupportedException or UnauthorizedAccessException)
        {
            return null;
        }

        while (!string.IsNullOrEmpty(candidate))
        {
            if (Directory.Exists(candidate))
            {
                try
                {
                    // Some providers wrap a path without checking whether it can be listed.
                    // Probe off the UI thread, then fall back to a parent if access fails.
                    await Task.Run(() =>
                    {
                        using var entries = Directory.EnumerateFileSystemEntries(candidate).GetEnumerator();
                        entries.MoveNext();
                    });
                    if (await resolve(candidate) is { } folder) return folder;
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    // A provider can reject an existing folder; try its parent.
                }
            }

            candidate = Path.GetDirectoryName(candidate);
        }

        return null;
    }
}
