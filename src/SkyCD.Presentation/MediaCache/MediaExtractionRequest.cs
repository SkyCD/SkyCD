using KnownPropertyKeys = SkyCD.SDK.Properties.KnownPropertyKeys;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Documents;
using SkyCD.Plugin.Host.Media;
using SkyCD.SDK.Capabilities.Media;

namespace SkyCD.Presentation.MediaCache;

/// <summary>
/// One host-scheduled extraction pass for a catalog entry. The caller supplies a factory that returns a
/// fresh readable stream per provider, exactly as <see cref="SkyCD.Plugin.Host.Media.MediaExtensionManager"/>
/// expects. Providers that read OS-assigned metadata take <see cref="SourcePath"/> instead of bytes.
/// </summary>
public sealed class MediaExtractionRequest
{
    public required string EntryId { get; init; }

    public required string Fingerprint { get; init; }

    public required MediaScanItem Item { get; init; }

    public required Func<CancellationToken, Task<Stream>> OpenSource { get; init; }

    /// <summary>
    /// Local path of the source while a scan has it available. Only OS metadata providers receive it, and
    /// it is never stored; without it those providers are skipped rather than cached as failures.
    /// </summary>
    public string? SourcePath { get; init; }

    /// <summary>
    /// An existing batch to stage into, normally the batch of the running scan so results are published
    /// together with the catalog entries. When null the scheduler opens and publishes its own batch.
    /// </summary>
    public string? BatchId { get; init; }

    /// <summary>Re-extract even when a current captured record already exists.</summary>
    public bool ForceRefresh { get; init; }

    /// <summary>
    /// Which matching providers this pass may execute. The default keeps whole-file hashing out of
    /// implicit extraction; adding files selects opt-in metadata providers separately.
    /// </summary>
    public SkyCD.Plugin.Host.Media.MediaProviderSelection ProviderSelection { get; init; } =
        SkyCD.Plugin.Host.Media.MediaProviderSelection.Standard;

    /// <summary>Builds a request from a catalog entry, deriving the fingerprint and source facts.</summary>
    public static MediaExtractionRequest ForCatalogEntry(
        CatalogDocument entry,
        Func<CancellationToken, Task<Stream>> openSource,
        IReadOnlyList<CatalogDocument>? catalog = null,
        string? batchId = null,
        bool forceRefresh = false,
        SkyCD.Plugin.Host.Media.MediaProviderSelection providerSelection =
            SkyCD.Plugin.Host.Media.MediaProviderSelection.Standard,
        string? temporarySourcePath = null,
        long? sourceSize = null,
        IDictionary<string, object?>? properties = null)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(openSource);
        ArgumentException.ThrowIfNullOrWhiteSpace(entry.Id);

        var sourcePath = ReadString(entry.Properties, KnownPropertyKeys.FullName);
        // The resolved type includes the extension map, so a provider that publishes a detected type only runs
        // when the source has no specific type yet.
        var contentType = ConfigFileContentType.Detect(sourcePath ?? entry.Name)
            ?? ConfigFileContentType.Detect(entry.Name, FindConfigParent(entry, catalog))
            ?? FileMimeTypeResolver.Resolve(entry);
        return new MediaExtractionRequest
        {
            EntryId = entry.Id,
            Fingerprint = MediaSourceFingerprint.ForCatalogEntry(entry, catalog),
            Item = new MediaScanItem(MediaSourceFingerprint.GetExtension(entry), contentType, sourceSize ?? entry.Size,
                GroupKey: GroupKeyFor(entry))
            {
                FileName = entry.Name,
                Properties = properties ?? new SkyCD.SDK.Properties.PropertiesCollection()
            },
            OpenSource = openSource,
            SourcePath = temporarySourcePath ?? sourcePath,
            BatchId = batchId,
            ForceRefresh = forceRefresh,
            ProviderSelection = providerSelection
        };
    }

    private static string? FindConfigParent(CatalogDocument entry, IReadOnlyList<CatalogDocument>? catalog) =>
        (entry.Name.Equals("config", StringComparison.OrdinalIgnoreCase) ||
         entry.Name.Equals("settings.json", StringComparison.OrdinalIgnoreCase) ||
         entry.Name.Equals("launch.json", StringComparison.OrdinalIgnoreCase) ||
         entry.Name.Equals("tasks.json", StringComparison.OrdinalIgnoreCase)) && entry.ParentId is not null
            ? catalog?.FirstOrDefault(candidate => candidate.Id == entry.ParentId)?.Name
            : null;

    private static string? ReadString(SkyCD.Documents.Collections.PropertiesCollection properties, string key) =>
        properties.TryGetValue(key, out var value) && value is not null ? value.ToString() : null;

    /// <summary>
    /// Hash of the containing folder, used by providers enforcing per-folder limits. The real identifier never
    /// leaves the host, and a missing parent yields no group.
    /// </summary>
    private static string? GroupKeyFor(CatalogDocument entry) =>
        string.IsNullOrEmpty(entry.ParentId)
            ? null
            : Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
                    System.Text.Encoding.UTF8.GetBytes(entry.ParentId)))[..16].ToLowerInvariant();
}
