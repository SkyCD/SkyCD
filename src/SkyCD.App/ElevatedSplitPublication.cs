using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace SkyCD.App;

internal static class ElevatedSplitPublication
{
    internal const string Command = "--publish-elevated-split";
    // The elevated process returns the number of published parts and a staging cleanup flag.
    private const int CleanupFailed = 1 << 30;
    private const string ManifestName = "publication.json";
    private const string CancelName = "cancel";

    internal static async Task<(int PublishedCount, bool CleanupFailed)> PublishAsync(string stagingFolder,
        string destinationFolder, IReadOnlyList<string> fileNames, CancellationToken cancellationToken)
    {
        var manifest = new Manifest(destinationFolder, fileNames.ToArray());
        await File.WriteAllTextAsync(Path.Combine(stagingFolder, ManifestName),
            JsonSerializer.Serialize(manifest), cancellationToken);
        using var registration = cancellationToken.Register(() =>
        {
            try
            {
                using var marker = File.Create(Path.Combine(stagingFolder, CancelName));
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // Publication may have already finished or the staging directory may be unavailable.
            }
        });
        cancellationToken.ThrowIfCancellationRequested();
        var result = await ElevatedCatalogSave.RunElevatedAsync(Command, stagingFolder);
        if (result is not >= 0 || (result.Value & ~CleanupFailed) > fileNames.Count)
        {
            return (0, false);
        }

        return (result.Value & ~CleanupFailed, (result.Value & CleanupFailed) != 0);
    }

    internal static int Publish(string sourceFolder)
    {
        var publishedCount = 0;
        var cleanupFailed = false;
        string? ownedDestination = null;
        var copiedCount = 0;
        try
        {
            if (!Path.IsPathFullyQualified(sourceFolder) ||
                !Guid.TryParseExact(Path.GetFileName(sourceFolder), "N", out _))
            {
                return 0;
            }

            var manifest = JsonSerializer.Deserialize<Manifest>(
                File.ReadAllText(Path.Combine(sourceFolder, ManifestName)));
            if (manifest is not { DestinationFolder: { } destinationFolder, FileNames: { } fileNames } ||
                !Path.IsPathFullyQualified(destinationFolder) ||
                fileNames.Length >= CleanupFailed ||
                fileNames.Any(name => string.IsNullOrEmpty(name) || name is "." or ".." ||
                    name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) ||
                fileNames.Distinct(StringComparer.OrdinalIgnoreCase).Count() != fileNames.Length)
            {
                return 0;
            }

            var cancelPath = Path.Combine(sourceFolder, CancelName);
            if (File.Exists(cancelPath))
            {
                return 0;
            }

            Directory.CreateDirectory(destinationFolder);
            var stagingFolder = Path.Combine(destinationFolder, $".skycd-split-{Path.GetFileName(sourceFolder)}");
            if (Path.Exists(stagingFolder))
            {
                return 0;
            }

            Directory.CreateDirectory(stagingFolder);
            ownedDestination = stagingFolder;
            for (var index = 0; index < fileNames.Length; index++)
            {
                if (File.Exists(cancelPath))
                {
                    throw new OperationCanceledException();
                }

                using var source = File.OpenRead(PartPath(sourceFolder, index));
                using var copy = new FileStream(PartPath(stagingFolder, index), FileMode.CreateNew, FileAccess.Write);
                copiedCount++;
                source.CopyTo(copy);
                copy.Flush(flushToDisk: true);
            }

            foreach (var fileName in fileNames)
            {
                if (File.Exists(cancelPath))
                {
                    break;
                }

                File.Move(PartPath(stagingFolder, publishedCount), Path.Combine(destinationFolder, fileName));
                publishedCount++;
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException or OperationCanceledException)
        {
            // The caller reports the published prefix and the output folder failure.
        }
        finally
        {
            if (ownedDestination is not null)
            {
                try
                {
                    for (var index = publishedCount; index < copiedCount; index++)
                    {
                        File.Delete(PartPath(ownedDestination, index));
                    }

                    Directory.Delete(ownedDestination);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    cleanupFailed = true;
                }
            }
        }

        return publishedCount | (cleanupFailed ? CleanupFailed : 0);
    }

    private static string PartPath(string folder, int index) => Path.Combine(folder, $"{index}.tmp");

    private sealed record Manifest(string DestinationFolder, string[] FileNames);
}
