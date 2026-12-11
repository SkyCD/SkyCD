using KnownPropertyKeys = SkyCD.SDK.Capabilities.Properties.KnownPropertyKeys;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using SkyCD.SDK.Plugins;
using SkyCD.SDK.Capabilities;
using SkyCD.SDK.Capabilities.Configuration;
using SkyCD.SDK.Capabilities.Media;

namespace SkyCD.Plugin.Host.Media;

public sealed record MediaProvider(string PluginId, string PluginVersion, IPluginCapability Capability)
{
    public int? PriorityOverride { get; init; } = MetadataPluginPriority.Read(Capability);
}

/// <summary>Runs only providers supplied by the existing enabled/compatible plugin pipeline.</summary>
public sealed class MediaExtensionManager
{
    private readonly MediaProvider[] providers;
    private readonly MediaExecutionLimits limits;
    private readonly Func<string, IReadOnlyDictionary<string, string?>>? settingsSource;
    private readonly SemaphoreSlim slots;
    private readonly ILogger<MediaExtensionManager>? logger;

    internal MetadataWorkQueue MetadataQueue { get; }

    public MediaExtensionManager(IEnumerable<MediaProvider> providers, MediaExecutionLimits? limits = null,
        Func<string, IReadOnlyDictionary<string, string?>>? settingsSource = null,
        ILogger<MediaExtensionManager>? logger = null, MetadataWorkQueue? metadataQueue = null)
    {
        this.providers = providers.Where(provider => IsMetadataProvider(provider)).ToArray();
        this.limits = limits ?? new MediaExecutionLimits();
        this.settingsSource = settingsSource;
        this.logger = logger;
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(this.limits.SourceBytes);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(this.limits.ArtifactBytes);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(this.limits.Concurrency);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(this.limits.TimeoutMilliseconds);
        slots = new SemaphoreSlim(this.limits.Concurrency);
        MetadataQueue = metadataQueue ?? new MetadataWorkQueue(this.limits.Concurrency);
    }

    public bool HasMetadataProviders => providers.Any(IsMetadataProvider);

    public bool HasStandardPreviewProviders => providers.Any(provider =>
        ResolveDescriptor(provider.Capability) is { IsOptIn: false } descriptor &&
        descriptor.Schema.PropertyKeys.Any(key => key is KnownPropertyKeys.CoverImage or KnownPropertyKeys.Thumbnail));

    /// <summary>Allows a provider to read a complete file while preserving the other execution limits.</summary>
    public MediaExecutionLimits GetWholeFileReadLimits(long length) =>
        limits with { SourceBytes = Math.Max(limits.SourceBytes, length) };

    /// <summary>The factory must return a new readable stream; the host owns and disposes it.</summary>
    /// <summary>
    /// Runs matching providers. A per-call <paramref name="limits"/> override exists for explicit operations
    /// such as whole-file hashing, whose source budget and duration are set by the requested file rather than
    /// by the preview defaults. <paramref name="sourcePath"/> is the validated local path of the source while
    /// it is available; providers that read OS-assigned metadata or sibling artwork need it and are skipped
    /// without it.
    /// </summary>
    /// <remarks>
    /// Providers that publish <see cref="KnownPropertyKeys.MimeType"/> run first when the source has no
    /// specific MIME type. A single accepted detection replaces the type every later provider receives, and
    /// providers that only match the refined type are added to the pass. Detection is best effort: its
    /// failures never produce a failed record.
    /// </remarks>
    public async Task<IReadOnlyList<MediaProviderResult>> ProcessAsync(MediaScanItem item,
        Func<CancellationToken, Task<Stream>> openSource, IProgress<MediaProgress>? progress = null,
        CancellationToken cancellationToken = default, MediaExecutionLimits? limits = null,
        MediaProviderSelection selection = MediaProviderSelection.Standard, string? sourcePath = null)
    {
        var effective = limits ?? this.limits;
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(effective.SourceBytes);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(effective.ArtifactBytes);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(effective.TimeoutMilliseconds);
        ApplySettings();

        var resolved = ResolveProviders(item, selection, cancellationToken).ToArray();
        var detectors = resolved.Where(candidate => IsContentTypeProvider(candidate.Provider, candidate.Descriptor))
            .ToArray();
        var collectors = resolved.Where(candidate => !IsContentTypeProvider(candidate.Provider, candidate.Descriptor))
            .ToList();
        var results = new List<(int Priority, MediaProviderResult Result)>();
        var pipeline = new MetadataPipeline(MetadataQueue, item.Properties);

        if (detectors.Length > 0)
        {
            var detections = new List<string?>(detectors.Length);
            await pipeline.RunAsync(detectors.Select(candidate =>
                CreateStage(candidate.Provider, candidate.Descriptor, bestEffort: true, detections)), cancellationToken);

            var refined = MediaMimeType.SelectRefined(item.ContentType, detections);
            if (detections.Count > 0) pipeline.SetProperty(KnownPropertyKeys.MimeType, refined ?? item.ContentType);

            if (refined is not null)
            {
                var refinedItem = item with { ContentType = refined };
                var selected = resolved.Select(candidate => ProviderKey(candidate.Provider))
                    .ToHashSet(StringComparer.Ordinal);
                var extra = ResolveProviders(refinedItem, selection, cancellationToken)
                    .Where(candidate => !IsContentTypeProvider(candidate.Provider, candidate.Descriptor) &&
                                        selected.Add(ProviderKey(candidate.Provider)));
                collectors = collectors.Concat(extra)
                    .OrderByDescending(candidate => IsMetadataProvider(candidate.Provider)
                        ? EffectivePriority(candidate.Provider, candidate.Descriptor)
                        : 0)
                    .ThenBy(static candidate => candidate.Provider.PluginId, StringComparer.Ordinal)
                    .ThenBy(static candidate => candidate.Provider.Capability.GetType().FullName, StringComparer.Ordinal)
                    .ToList();
                item = refinedItem;
            }
        }

        await pipeline.RunAsync(collectors.Select(candidate =>
            CreateStage(candidate.Provider, candidate.Descriptor, bestEffort: false)), cancellationToken);
        return results.OrderByDescending(r => r.Priority).Select(r => r.Result).ToArray();

        MetadataStage CreateStage(MediaProvider provider, MediaDescriptor descriptor,
            bool bestEffort, List<string?>? detections = null) =>
            new(IsMetadataProvider(provider) ? EffectivePriority(provider, descriptor) : 0, async (editable, token) =>
            {
                var executed = await ExecuteAsync(provider, descriptor, item with { Properties = editable },
                    openSource, progress, token, effective, selection, sourcePath, bestEffort);
                if (executed is not { } result) return;

                if (detections is not null)
                {
                    detections.Add(MediaMimeType.ReadDetected(result.Result.Schema, result.Result.Properties));
                    if (!result.Result.Failed && result.Result.Properties is not { Count: > 0 }) return;
                }

                results.Add(result);
            });
    }

    private async Task<(int Priority, MediaProviderResult Result)?> ExecuteAsync(MediaProvider provider,
        MediaDescriptor descriptor, MediaScanItem item, Func<CancellationToken, Task<Stream>> openSource,
        IProgress<MediaProgress>? progress, CancellationToken cancellationToken, MediaExecutionLimits effective,
        MediaProviderSelection selection, string? sourcePath, bool bestEffort)
    {
        if (provider.Capability is IMediaPreviewAvailability { PreviewUnavailableReason: { } reason })
        {
            // The decoder is known to be missing before any work starts: one clearly named
            // warning per plugin (collapsed by fingerprint in the dialog) and no per-file
            // error spam, while the entry outcome stays stored (issue #1202).
            var itemName = sourcePath is null ? null : Path.GetFileName(sourcePath);
            PluginFailure.Publish(provider.Capability.GetType(), "media",
                new PreviewDecoderUnavailableException(reason), provider.PluginId, reason, itemName,
                isWarning: true);
            return null;
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(effective.TimeoutMilliseconds);
        var schemaId = descriptor.Schema.Id;
        if (logger?.IsEnabled(LogLevel.Debug) == true)
        {
            logger.LogDebug("Running media provider {PluginId} schema {SchemaId} for {Selection}.",
                provider.PluginId, schemaId, selection);
        }

        var published = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var operation = RunAsync(provider, descriptor, item, openSource, progress, timeout.Token, effective, sourcePath,
            published);

        try
        {
            var result = await operation.WaitAsync(timeout.Token);
            if (logger?.IsEnabled(LogLevel.Debug) == true)
            {
                logger.LogDebug("Media provider {PluginId} schema {SchemaId} finished (returned result: {HasResult}).",
                    provider.PluginId, schemaId, result.HasValue);
            }

            return result;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            Observe(operation);
            logger?.LogDebug("Media provider {PluginId} schema {SchemaId} was canceled.", provider.PluginId, schemaId);
            throw;
        }
        catch (Exception exception)
        {
            Observe(operation);
            if (bestEffort)
            {
                // A detector that cannot read or parse the source is an expected outcome, not a failed
                // entry: the existing type is kept and later collectors still run.
                logger?.LogDebug(
                    "Media MIME detector {PluginId} schema {SchemaId} gave no result (timeout: {TimedOut}, exception: {ExceptionType}).",
                    provider.PluginId, schemaId, timeout.IsCancellationRequested, exception.GetType().Name);
                var detected = ValidateProperties(descriptor.Schema, item.Properties, published, effective, allowPartial: true);
                return detected.Count == 0 ? null
                    : (EffectivePriority(provider, descriptor), new MediaProviderResult(provider.PluginId,
                        provider.PluginVersion, provider.Capability.GetType().FullName!, descriptor.Schema,
                        detected, true, timeout.IsCancellationRequested, FirstLine(exception.Message)));
            }

            logger?.LogWarning("Media provider {PluginId} schema {SchemaId} failed (timeout: {TimedOut}, exception: {ExceptionType}).",
                provider.PluginId, schemaId, timeout.IsCancellationRequested, exception.GetType().Name);
            var itemName = sourcePath is null ? null : Path.GetFileName(sourcePath);
            PluginFailure.Publish(provider.Capability.GetType(), "media", exception, provider.PluginId,
                FirstLine(exception.Message), itemName);
            // Record the provider failure even for an optional preview. The cache treats a failed
            // refresh as "keep the previous capture", and callers tell a timed-out poster from a
            // stored one by this result. The dialog still collapses the published failure by
            // fingerprint, so a missing poster does not spam one error line per file.
            var partial = ValidateProperties(descriptor.Schema, item.Properties, published, effective, allowPartial: true);
            return (EffectivePriority(provider, descriptor), new MediaProviderResult(provider.PluginId,
                provider.PluginVersion, provider.Capability.GetType().FullName!, descriptor.Schema,
                partial, true, timeout.IsCancellationRequested, FirstLine(exception.Message)));
        }
    }

    /// <summary>
    /// Identities of the registered providers that would run for the source, in the same deterministic
    /// order <see cref="ProcessAsync"/> uses. Lets a host decide whether cached results are still current
    /// without executing any plugin.
    /// </summary>
    public IReadOnlyList<MediaProviderIdentity> ResolveProviders(MediaScanItem item,
        MediaProviderSelection selection = MediaProviderSelection.All)
    {
        ArgumentNullException.ThrowIfNull(item);

        var revisions = SettingsRevisions(ApplySettings());
        var identities = new List<MediaProviderIdentity>();
        foreach (var (provider, descriptor) in ResolveProviders(item, selection, CancellationToken.None))
        {
            identities.Add(new MediaProviderIdentity(
                provider.PluginId,
                provider.PluginVersion,
                provider.Capability.GetType().FullName!,
                descriptor.Schema.Id,
                descriptor.Schema.Version,
                EffectivePriority(provider, descriptor),
                descriptor.Schema,
                revisions.TryGetValue(provider.PluginId, out var revision) ? revision : string.Empty));
        }

        return identities;
    }

    /// <summary>
    /// Pushes the persisted settings of each plugin to its capability before descriptors are resolved, so a
    /// configured extension list or an enabled/disabled option is visible to matching and extraction alike.
    /// Returns the settings that were pushed, keyed by plugin.
    /// </summary>
    private Dictionary<string, IReadOnlyDictionary<string, string?>> ApplySettings()
    {
        var byPlugin = new Dictionary<string, IReadOnlyDictionary<string, string?>>(StringComparer.OrdinalIgnoreCase);
        if (settingsSource is null)
        {
            return byPlugin;
        }

        foreach (var provider in providers)
        {
            if (provider.Capability is not IPluginSettingsConsumer consumer)
            {
                continue;
            }

            try
            {
                if (!byPlugin.TryGetValue(provider.PluginId, out var settings))
                {
                    settings = settingsSource(provider.PluginId)
                               ?? new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
                    byPlugin[provider.PluginId] = settings;
                }

                consumer.ApplySettings(settings);
            }
            catch (Exception exception)
            {
                PluginFailure.Publish(provider.Capability.GetType(), "media-settings", exception);
            }
        }

        return byPlugin;
    }

    /// <summary>
    /// Stable per-plugin digest of the persisted settings; empty when none are stored. Providers report it in
    /// their identity, so changing an option makes earlier cached results stale like a schema change does.
    /// </summary>
    private static Dictionary<string, string> SettingsRevisions(
        Dictionary<string, IReadOnlyDictionary<string, string?>> settingsByPlugin)
    {
        var revisions = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (pluginId, settings) in settingsByPlugin)
        {
            if (settings.Count == 0)
            {
                continue;
            }

            var canonical = string.Join('\n', settings
                .Where(setting => !string.IsNullOrWhiteSpace(setting.Key))
                .OrderBy(setting => setting.Key, StringComparer.Ordinal)
                .Select(setting => setting.Key + '=' + setting.Value));
            revisions[pluginId] = Convert.ToHexString(SHA256.HashData(Encoding.Unicode.GetBytes(canonical)))
                .ToLowerInvariant();
        }

        return revisions;
    }

    private IEnumerable<(MediaProvider Provider, MediaDescriptor Descriptor)> ResolveProviders(
        MediaScanItem item, MediaProviderSelection selection, CancellationToken cancellationToken)
    {
        var candidates = new List<(MediaProvider Provider, MediaDescriptor Descriptor)>();
        foreach (var provider in providers)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                if (ResolveDescriptor(provider.Capability) is { } descriptor &&
                    IsSelected(provider, descriptor, item, selection))
                {
                    candidates.Add((provider, descriptor));
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                PluginFailure.Publish(provider.Capability.GetType(), "media-descriptor", exception);
            }
        }

        return candidates
            .OrderByDescending(candidate => IsMetadataProvider(candidate.Provider)
                ? EffectivePriority(candidate.Provider, candidate.Descriptor)
                : 0)
            .ThenBy(static candidate => candidate.Provider.PluginId, StringComparer.Ordinal)
            .ThenBy(static candidate => candidate.Provider.Capability.GetType().FullName, StringComparer.Ordinal);
    }

    private static int EffectivePriority(MediaProvider provider, MediaDescriptor descriptor) =>
        IsMetadataProvider(provider) ? provider.PriorityOverride ?? descriptor.Priority : descriptor.Priority;

    private static MediaDescriptor? ResolveDescriptor(IPluginCapability capability) =>
        (capability as IMetadataGatherer)?.FileDescriptor;

    private static bool IsMetadataProvider(MediaProvider provider) =>
        provider.Capability is IMetadataGatherer gatherer && gatherer.Scopes.HasFlag(MetadataGatheringScope.File);

    /// <summary>A metadata provider that can replace a generic source type before other collectors run.</summary>
    private static bool IsContentTypeProvider(MediaProvider provider, MediaDescriptor descriptor) =>
        IsMetadataProvider(provider) && MediaMimeType.DeclaresDetectionField(descriptor.Schema);

    private static string ProviderKey(MediaProvider provider) =>
        provider.PluginId + '\n' + provider.Capability.GetType().FullName;

    private async Task<(int Priority, MediaProviderResult Result)?> RunAsync(MediaProvider provider, MediaDescriptor descriptor,
        MediaScanItem item, Func<CancellationToken, Task<Stream>> openSource, IProgress<MediaProgress>? progress,
        CancellationToken token, MediaExecutionLimits limits, string? sourcePath, ISet<string> published)
    {
        await slots.WaitAsync(token);
        try
        {
            return await Task.Run<(int Priority, MediaProviderResult Result)?>(async () =>
            {
                token.ThrowIfCancellationRequested();
                ValidateSchema(descriptor.Schema);
                var localPath = sourcePath is not null && Path.IsPathFullyQualified(sourcePath) ? sourcePath : null;
                var fileName = item.FileName ?? (localPath is null ? "source" + item.Extension : Path.GetFileName(localPath));
                var target = localPath is null ? MetadataTarget.Text(fileName) : MetadataTarget.FilePath(localPath);
                using var input = new FileMetadataGatheringInput(openSource, limits.SourceBytes, token)
                {
                    FileName = fileName,
                    GroupKey = item.GroupKey,
                    Progress = progress
                };
                var gatherer = (IMetadataGatherer)provider.Capability;
                var result = await MetadataGathererInput.GatherAsync(gatherer, target, item.Properties, token, input, published,
                    (KnownPropertyKeys.MimeType, item.ContentType), ("Length", item.Length)).ConfigureAwait(false);

                if (result is null) return null;

                var properties = ValidateProperties(descriptor.Schema, item.Properties, published, limits);
                return (EffectivePriority(provider, descriptor),
                    new MediaProviderResult(provider.PluginId, provider.PluginVersion, provider.Capability.GetType().FullName!,
                        descriptor.Schema with
                        {
                            PropertyKeys = descriptor.Schema.PropertyKeys.ToArray(),
                            Units = descriptor.Schema.Units?.ToDictionary(unit => unit.Key, unit => unit.Value,
                                StringComparer.Ordinal)
                        }, properties, false, false));
            });
        }
        finally
        {
            slots.Release();
        }
    }

    private static bool Matches(MediaDescriptor descriptor, MediaScanItem item) =>
        descriptor.Extensions.Contains("*", StringComparer.Ordinal) ||
        descriptor.ContentTypes.Contains("*", StringComparer.Ordinal) ||
        descriptor.Extensions.Contains(item.Extension, StringComparer.OrdinalIgnoreCase) ||
        (item.ContentType is not null && descriptor.ContentTypes.Contains(item.ContentType, StringComparer.OrdinalIgnoreCase));

    private static bool IsSelected(MediaProvider provider, MediaDescriptor descriptor, MediaScanItem item,
        MediaProviderSelection selection)
    {
        if (!Matches(descriptor, item))
        {
            return false;
        }

        // A known, specific type is never second-guessed by signature detection; that also keeps the
        // detector's identity out of the cache for files that cannot be refined.
        if (IsContentTypeProvider(provider, descriptor) && !MediaMimeType.IsGeneric(item.ContentType))
        {
            return false;
        }

        return selection switch
        {
            MediaProviderSelection.Standard or MediaProviderSelection.StandardMetadata => !descriptor.IsOptIn,
            MediaProviderSelection.OptInOnly or MediaProviderSelection.OptInMetadata => descriptor.IsOptIn,
            _ => true
        };
    }

    private static void ValidateSchema(MediaMetadataSchema schema)
    {
        if (string.IsNullOrWhiteSpace(schema.Id) || schema.Version < 1 ||
            schema.PropertyKeys.Any(string.IsNullOrWhiteSpace) ||
            schema.PropertyKeys.Distinct(StringComparer.Ordinal).Count() != schema.PropertyKeys.Count ||
            schema.Units is not null && schema.Units.Any(unit =>
                !schema.PropertyKeys.Contains(unit.Key, StringComparer.Ordinal) || string.IsNullOrWhiteSpace(unit.Value)))
            throw new MediaLimitExceededException("metadata schema");
    }

    private static IReadOnlyDictionary<string, object> ValidateProperties(MediaMetadataSchema schema,
        IDictionary<string, object> gathered, ISet<string> published, MediaExecutionLimits limits, bool allowPartial = false)
    {
        var properties = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        long bytes = 0;
        lock (gathered)
        {
            foreach (var key in schema.PropertyKeys)
            {
                if (!published.Contains(key) || !gathered.TryGetValue(key, out var value)) continue;

                var valueBytes = value switch
                {
                    string text => (long)Encoding.UTF8.GetByteCount(text),
                    long or bool or DateTimeOffset => 32,
                    double number when double.IsFinite(number) => 32,
                    MediaPreviewArtifact image when !string.IsNullOrWhiteSpace(image.ContentType) => image.Data.Length,
                    _ => -1
                };
                if (valueBytes < 0)
                {
                    if (allowPartial) continue;
                    throw new MediaLimitExceededException("metadata schema");
                }

                var fieldBytes = Encoding.UTF8.GetByteCount(key) + valueBytes;
                if (fieldBytes > limits.ArtifactBytes - bytes)
                {
                    if (allowPartial) continue;
                    throw new MediaLimitExceededException("artifact bytes");
                }

                bytes += fieldBytes;
                if (value is MediaPreviewArtifact imageValue)
                    value = new MediaPreviewArtifact(imageValue.ContentType, imageValue.Data.ToArray());
                properties.Add(key, value);
            }
        }
        return properties;
    }

    private static string FirstLine(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        var newline = value.IndexOf('\n');
        if (newline >= 0)
        {
            value = value.Substring(0, newline);
        }

        return value.TrimEnd('\r').Trim();
    }

    private static void Observe(Task task) => _ = task.ContinueWith(t => _ = t.Exception,
        CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
}
