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
        this.providers = providers.Where(provider => IsMetadataProvider(provider) ||
            provider.Capability is IMediaPreviewCapability or ILocalMediaPreviewCapability).ToArray();
        this.limits = limits ?? new MediaExecutionLimits();
        this.settingsSource = settingsSource;
        this.logger = logger;
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(this.limits.SourceBytes);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(this.limits.ArtifactBytes);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(this.limits.Concurrency);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(this.limits.TimeoutMilliseconds);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(this.limits.ProbeBytes);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(this.limits.ProbeTimeoutMilliseconds);
        slots = new SemaphoreSlim(this.limits.Concurrency);
        MetadataQueue = metadataQueue ?? new MetadataWorkQueue(this.limits.Concurrency);
    }

    public bool HasMetadataProviders => providers.Any(IsMetadataProvider);

    public bool HasStandardPreviewProviders => providers.Any(provider => provider.Capability switch
    {
        IMediaPreviewCapability preview => !preview.Descriptor.IsOptIn,
        ILocalMediaPreviewCapability local => !local.Descriptor.IsOptIn,
        _ => false
    });

    /// <summary>Allows a provider to read a complete file while preserving the other execution limits.</summary>
    public MediaExecutionLimits GetWholeFileReadLimits(long length) =>
        limits with { SourceBytes = Math.Max(limits.SourceBytes, length) };

    /// <summary>True when a preview would be produced by an indexing pass.</summary>
    public bool HasIndexingPreviewProviders => providers.Any(provider => provider.Capability switch
    {
        IMediaPreviewCapability preview => preview.Descriptor is { IsOptIn: false, IndexTimePreview: true },
        ILocalMediaPreviewCapability local => local.Descriptor is { IsOptIn: false, IndexTimePreview: true },
        _ => false
    });

    /// <summary>The factory must return a new readable stream; the host owns and disposes it.</summary>
    /// <summary>
    /// Runs matching providers. A per-call <paramref name="limits"/> override exists for explicit operations
    /// such as whole-file hashing, whose source budget and duration are set by the requested file rather than
    /// by the preview defaults. <paramref name="sourcePath"/> is the validated local path of the source while
    /// it is available; providers that read OS-assigned metadata or sibling artwork need it and are skipped
    /// without it.
    /// </summary>
    /// <remarks>
    /// Providers that publish <see cref="MediaMimeType.SchemaFieldKey"/> run first when the source has no
    /// specific MIME type. A single accepted detection replaces the type every later provider receives, and
    /// providers that only match the refined type are added to the pass. Detection is best effort: its
    /// failures never produce a failed record.
    /// </remarks>
    public async Task<IReadOnlyList<MediaProviderResult>> ProcessAsync(MediaItem item,
        Func<CancellationToken, Task<Stream>> openSource, IProgress<MediaProgress>? progress = null,
        CancellationToken cancellationToken = default, MediaExecutionLimits? limits = null,
        MediaProviderSelection selection = MediaProviderSelection.Standard, string? sourcePath = null)
    {
        var effective = limits ?? this.limits;
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(effective.SourceBytes);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(effective.ArtifactBytes);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(effective.TimeoutMilliseconds);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(effective.ProbeBytes);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(effective.ProbeTimeoutMilliseconds);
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

            if (MediaMimeType.SelectRefined(item.ContentType, detections) is { } refined)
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
                if (executed is not { } result) return null;

                results.Add(result);
                if (result.Result.Failed || !IsMetadataProvider(provider)) return null;

                detections?.Add(MediaMimeType.ReadDetected(result.Result.Schema, result.Result.Metadata));
                return properties =>
                {
                    properties.Merge(result.Result.Metadata?.Values);
                    if (result.Result.GatheredFacts is { } facts) properties.Merge(facts);
                };
            });
    }

    private static (int Priority, MediaProviderResult Result) FailedResult(MediaProvider provider,
        MediaDescriptor descriptor, MetadataGatheringResult result) =>
        (EffectivePriority(provider, descriptor), new MediaProviderResult(provider.PluginId, provider.PluginVersion,
            provider.Capability.GetType().FullName!, descriptor.Schema, null, null, true, false, result.Error));

    private async Task<(int Priority, MediaProviderResult Result)?> ExecuteAsync(MediaProvider provider,
        MediaDescriptor descriptor, MediaItem item, Func<CancellationToken, Task<Stream>> openSource,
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

        var operation = RunAsync(provider, descriptor, item, openSource, progress, timeout.Token, effective, selection,
            sourcePath);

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
                return null;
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
            return (int.MinValue, Failure(provider, timeout.IsCancellationRequested,
                FirstLine(exception.Message)));
        }
    }

    /// <summary>
    /// Identities of the registered providers that would run for the source, in the same deterministic
    /// order <see cref="ProcessAsync"/> uses. Lets a host decide whether cached results are still current
    /// without executing any plugin.
    /// </summary>
    public IReadOnlyList<MediaProviderIdentity> ResolveProviders(MediaItem item,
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
                descriptor.Schema.Fields,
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
        MediaItem item, MediaProviderSelection selection, CancellationToken cancellationToken)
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

    private static MediaDescriptor? ResolveDescriptor(IPluginCapability capability) => capability switch
    {
        IMetadataGatherer gatherer => gatherer.FileDescriptor,
        IMediaMetadataCapability metadata => metadata.Descriptor,
        ILocalMediaMetadataCapability local => local.Descriptor,
        IMediaPreviewCapability preview => preview.Descriptor,
        ILocalMediaPreviewCapability localPreview => localPreview.Descriptor,
        _ => null
    };

    private static bool IsMetadataProvider(MediaProvider provider) =>
        provider.Capability is IMediaMetadataCapability or ILocalMediaMetadataCapability ||
        provider.Capability is IMetadataGatherer gatherer && gatherer.Scopes.HasFlag(MetadataGatheringScope.File);

    /// <summary>A metadata provider that can replace a generic source type before other collectors run.</summary>
    private static bool IsContentTypeProvider(MediaProvider provider, MediaDescriptor descriptor) =>
        IsMetadataProvider(provider) && MediaMimeType.DeclaresDetectionField(descriptor.Schema);

    private static string ProviderKey(MediaProvider provider) =>
        provider.PluginId + '\n' + provider.Capability.GetType().FullName;

    private static async Task<MetadataGatheringResult?> GatherFileAsync(MediaProvider provider, MediaItem item,
        IMediaSource? source, string? localPath, IProgress<MediaProgress>? progress, CancellationToken token)
    {
        if (provider.Capability is IMetadataGatherer gatherer)
        {
            var target = localPath is not null && Path.IsPathFullyQualified(localPath)
                ? MetadataTarget.FilePath(localPath)
                : MetadataTarget.Text(item.Extension);
            var input = new MetadataGatheringInput
            {
                File = item,
                FileSource = source,
                Progress = progress
            };
            return await MetadataGathererInput.GatherAsync(gatherer, target, item.Properties, token, input,
                ("ContentType", item.ContentType), ("Extension", item.Extension),
                ("Length", item.Length.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                ("GroupKey", item.GroupKey)).ConfigureAwait(false);
        }

        // Adapt published providers while retaining their typed results and progress reporting.
        var extraction = provider.Capability is ILocalMediaMetadataCapability local
            ? await local.ExtractAsync(new LocalMediaContext(localPath!, item.Extension, item.ContentType, item.Length)
            {
                Properties = item.Properties
            }, progress, token).ConfigureAwait(false)
            : await ((IMediaMetadataCapability)provider.Capability)
                .ExtractAsync(item, source!, progress, token).ConfigureAwait(false);
        return new MetadataGatheringResult(provider.PluginId, null, true, NoFacts, null) { Extraction = extraction };
    }

    private static readonly IReadOnlyDictionary<string, string> NoFacts = new Dictionary<string, string>();

    private async Task<(int Priority, MediaProviderResult Result)?> RunAsync(MediaProvider provider, MediaDescriptor descriptor,
        MediaItem item, Func<CancellationToken, Task<Stream>> openSource,
        IProgress<MediaProgress>? progress, CancellationToken token, MediaExecutionLimits limits,
        MediaProviderSelection selection, string? sourcePath)
    {
        await slots.WaitAsync(token);
        Task? pendingProbe = null;
        Stream? pendingProbeStream = null;
        try
        {
            // Task.Run guards synchronous plugin entry points. Check the token in the worker
            // so a queued request whose cancellation raced with slot acquisition does not start
            // plugin work. An uncooperative plugin that already started keeps its slot until exit.
            return await Task.Run(async () =>
            {
                token.ThrowIfCancellationRequested();
                ValidateSchema(descriptor.Schema);
                MediaExtractionResult? extraction = null;
                MediaPreviewResult? artifacts = null;
                IReadOnlyDictionary<string, string>? gatheredFacts = null;
                if (provider.Capability is ILocalMediaMetadataCapability or ILocalMediaPreviewCapability)
                {
                    // Path-addressed metadata and artwork are unavailable to a provider without a validated
                    // local source; reporting a failure would wrongly downgrade cached values.
                    if (string.IsNullOrWhiteSpace(sourcePath)) return null;
                    var context = new LocalMediaContext(sourcePath, item.Extension, item.ContentType, item.Length)
                    {
                        Properties = item.Properties
                    };
                    if (provider.Capability is ILocalMediaFormatProbe localProbe &&
                        !await ProbeAsync(probeToken => localProbe.CanHandleAsync(context, probeToken),
                            limits, token, pending => pendingProbe = pending))
                    {
                        return null;
                    }
                    if (IsMetadataProvider(provider))
                    {
                        var raw = await GatherFileAsync(provider, item, null, context.Path, progress, token);
                        extraction = ValidateExtraction(descriptor, raw!.Extraction!, limits);
                    }
                    if (provider.Capability is ILocalMediaPreviewCapability localPreview && RunsPreview(selection, descriptor))
                    {
                        var raw = await localPreview.GeneratePreviewAsync(context, progress, token);
                        artifacts = ValidateArtifacts(raw, limits);
                    }
                }
                else
                {
                    Stream? stream = null;
                    async Task<Stream> GetStreamAsync(CancellationToken cancellationToken) =>
                        stream ??= await openSource(cancellationToken);
                    if (provider.Capability is not IMetadataGatherer || provider.Capability is IMediaFormatProbe)
                        await GetStreamAsync(token);

                    var skipped = false;
                    try
                    {
                        var prefix = ReadOnlyMemory<byte>.Empty;
                        if (provider.Capability is IMediaFormatProbe probe)
                        {
                            var probeSource = new ProbeSource(stream!, item.Length, limits.ProbeBytes, token);
                            if (!await ProbeAsync(probeToken => probe.CanHandleAsync(item, probeSource, probeToken),
                                limits, token, pending =>
                                {
                                    pendingProbe = pending;
                                    pendingProbeStream = stream;
                                }))
                            {
                                return null;
                            }
                            prefix = probeSource.RecordedPrefix;
                        }

                        var source = new BoundedSource(GetStreamAsync, item.Length, limits.SourceBytes, token, prefix);
                        if (IsMetadataProvider(provider))
                        {
                            var raw = await GatherFileAsync(provider, item, source, sourcePath, progress, token);
                            skipped = raw is null;
                            if (raw is not null)
                            {
                                if (!raw.Succeeded)
                                    return FailedResult(provider, descriptor, raw);
                                gatheredFacts = raw.Facts;
                                if (raw.Extraction is not null || provider.Capability is IMediaMetadataCapability)
                                    extraction = ValidateExtraction(descriptor, raw.Extraction!, limits);
                            }
                        }
                        if (provider.Capability is IMediaPreviewCapability previewCapability && RunsPreview(selection, descriptor))
                        {
                            var raw = await previewCapability.GeneratePreviewAsync(item, source, progress, token);
                            artifacts = ValidateArtifacts(raw, limits);
                        }
                        else if (skipped)
                        {
                            return null;
                        }
                    }
                    finally
                    {
                        if (stream is not null && pendingProbeStream is null) await stream.DisposeAsync();
                    }
                }
                return ((int Priority, MediaProviderResult Result)?)(EffectivePriority(provider, descriptor),
                    new MediaProviderResult(provider.PluginId, provider.PluginVersion,
                        provider.Capability.GetType().FullName!,
                        descriptor.Schema with { Fields = descriptor.Schema.Fields.ToArray() }, extraction, artifacts, false, false)
                    {
                        GatheredFacts = gatheredFacts
                    });
            });
        }
        finally
        {
            if (pendingProbe is null)
            {
                slots.Release();
            }
            else
            {
                Observe(ReleaseAfterProbeAsync(pendingProbe, pendingProbeStream));
            }
        }
    }

    private static bool Matches(MediaDescriptor descriptor, MediaItem item) =>
        descriptor.Extensions.Contains("*", StringComparer.Ordinal) ||
        descriptor.ContentTypes.Contains("*", StringComparer.Ordinal) ||
        descriptor.Extensions.Contains(item.Extension, StringComparer.OrdinalIgnoreCase) ||
        (item.ContentType is not null && descriptor.ContentTypes.Contains(item.ContentType, StringComparer.OrdinalIgnoreCase));

    private static bool IsSelected(MediaProvider provider, MediaDescriptor descriptor, MediaItem item,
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
            MediaProviderSelection.Standard => !descriptor.IsOptIn,
            MediaProviderSelection.OptInOnly => descriptor.IsOptIn,
            MediaProviderSelection.StandardMetadata => !descriptor.IsOptIn &&
                (IsMetadataProvider(provider) ||
                 ((provider.Capability is IMediaPreviewCapability or ILocalMediaPreviewCapability) &&
                  descriptor.IndexTimePreview)),
            MediaProviderSelection.OptInMetadata => IsMetadataProvider(provider) && descriptor.IsOptIn,
            _ => true
        };
    }

    /// <summary>
    /// Whether this pass may generate the provider's preview. A metadata-only pass never runs previews it
    /// was not explicitly made responsible for; indexing runs only providers that opted into indexing.
    /// </summary>
    private static bool RunsPreview(MediaProviderSelection selection, MediaDescriptor descriptor) => selection switch
    {
        MediaProviderSelection.OptInMetadata => false,
        MediaProviderSelection.StandardMetadata => descriptor is { IsOptIn: false, IndexTimePreview: true },
        _ => true
    };

    private static void ValidateSchema(MediaMetadataSchema schema)
    {
        if (string.IsNullOrWhiteSpace(schema.Id) || schema.Version < 1 ||
            schema.Fields.Any(f => string.IsNullOrWhiteSpace(f.Key) || !Enum.IsDefined(f.Type)) ||
            schema.Fields.Select(f => f.Key).Distinct(StringComparer.Ordinal).Count() != schema.Fields.Count)
            throw new MediaLimitExceededException("metadata schema");
    }

    private static MediaExtractionResult ValidateExtraction(MediaDescriptor descriptor, MediaExtractionResult raw,
        MediaExecutionLimits limits)
    {
        var extraction = new MediaExtractionResult(raw.Values.ToArray());
        if (extraction.Values.Sum(v => (long)Encoding.UTF8.GetByteCount(v.Text ?? string.Empty) + Encoding.UTF8.GetByteCount(v.Key) + 32) > limits.ArtifactBytes)
            throw new MediaLimitExceededException("metadata bytes");
        if (extraction.Values.Select(v => v.Key).Distinct(StringComparer.Ordinal).Count() != extraction.Values.Count)
            throw new MediaLimitExceededException("duplicate metadata key");
        foreach (var value in extraction.Values)
        {
            var field = descriptor.Schema.Fields.SingleOrDefault(f => f.Key == value.Key);
            if (field is null || field.Type != value.Type || !ValidValue(value))
                throw new MediaLimitExceededException("metadata schema");
        }

        return extraction;
    }

    /// <summary>Copies preview artifacts so a provider cannot mutate them after returning, within the output bound.</summary>
    private static MediaPreviewResult ValidateArtifacts(MediaPreviewResult raw, MediaExecutionLimits limits)
    {
        long bytes = 0;
        var copies = new List<MediaPreviewArtifact>();
        foreach (var artifact in raw.Artifacts)
        {
            bytes = checked(bytes + artifact.Data.Length);
            if (bytes > limits.ArtifactBytes || string.IsNullOrWhiteSpace(artifact.ContentType))
                throw new MediaLimitExceededException("artifact bytes");
            copies.Add(new MediaPreviewArtifact(artifact.ContentType, artifact.Data.ToArray()));
        }

        return new MediaPreviewResult(copies.ToArray());
    }

    private static bool ValidValue(MediaMetadataValue value) =>
        (value.Text is null ? 0 : 1) + (value.Integer.HasValue ? 1 : 0) + (value.Number.HasValue ? 1 : 0) +
        (value.Boolean.HasValue ? 1 : 0) + (value.Timestamp.HasValue ? 1 : 0) == 1 && value.Type switch
        {
            MediaMetadataType.Text => value.Text is not null,
            MediaMetadataType.Integer => value.Integer.HasValue,
            MediaMetadataType.Number => value.Number.HasValue && double.IsFinite(value.Number.Value),
            MediaMetadataType.Boolean => value.Boolean.HasValue,
            MediaMetadataType.Timestamp => value.Timestamp.HasValue,
            _ => false
        };

    private static MediaProviderResult Failure(MediaProvider provider, bool timedOut, string? reason) =>
        new(provider.PluginId, provider.PluginVersion, provider.Capability.GetType().FullName!, null, null, null,
            true, timedOut, reason);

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

    /// <summary>
    /// A rejected, faulted or timed-out probe does not select the provider. A probe that may
    /// outlive the wait transfers the worker slot and its optional stream to deferred cleanup.
    /// </summary>
    private static async Task<bool> ProbeAsync(Func<CancellationToken, ValueTask<bool>> probe,
        MediaExecutionLimits limits, CancellationToken token, Action<Task> deferCleanup)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(limits.ProbeTimeoutMilliseconds);
        Task<bool>? operation = null;
        try
        {
            operation = probe(timeout.Token).AsTask();
            return await operation.WaitAsync(timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested)
        {
            if (operation is not null)
            {
                deferCleanup(operation);
            }
            token.ThrowIfCancellationRequested();
            return false;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private async Task ReleaseAfterProbeAsync(Task probe, Stream? stream)
    {
        try
        {
            await probe.ConfigureAwait(false);
        }
        catch (Exception)
        {
            // Probe faults are treated as format rejection, even after the caller has returned.
        }
        finally
        {
            try
            {
                if (stream is not null) await stream.DisposeAsync().ConfigureAwait(false);
            }
            finally
            {
                slots.Release();
            }
        }
    }

    private sealed class BoundedSource(Func<CancellationToken, Task<Stream>> getStream, long length, long budget, CancellationToken operationToken,
        ReadOnlyMemory<byte> prefix = default) : IMediaSource
    {
        private readonly SemaphoreSlim reader = new(1);
        private long remaining = budget;
        private long streamPosition = prefix.Length;
        public long Length => length;
        public long RemainingReadBytes => Interlocked.Read(ref remaining);

        public async ValueTask<ReadOnlyMemory<byte>> ReadAsync(long offset, int count, CancellationToken cancellationToken)
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, operationToken);
            cancellationToken = linked.Token;
            await reader.WaitAsync(cancellationToken);
            try
            {
                if (offset < 0 || count < 0 || offset > Length || count > Length - offset || count > remaining)
                    throw new MediaLimitExceededException("source bytes");
                remaining -= count;
                var bytes = new byte[count];
                // Bytes the probe already consumed are replayed from memory, so extraction starts at
                // offset 0 with its full budget even for a non-seekable source.
                var replayed = (int)Math.Min(count, Math.Max(0, prefix.Length - offset));
                if (replayed > 0) prefix.Span.Slice((int)offset, replayed).CopyTo(bytes);
                if (replayed < count)
                {
                    var stream = await getStream(cancellationToken);
                    var tail = offset + replayed;
                    if (stream.CanSeek) stream.Position = tail;
                    else if (tail != streamPosition) throw new MediaLimitExceededException("source seek");
                    await stream.ReadExactlyAsync(bytes.AsMemory(replayed), cancellationToken);
                    streamPosition = tail + count - replayed;
                }
                return bytes;
            }
            finally { reader.Release(); }
        }
    }

    /// <summary>
    /// Probe source with its own byte budget that records the contiguous header it served, so extraction can
    /// replay those bytes from offset 0 without reopening the source.
    /// </summary>
    private sealed class ProbeSource(Stream stream, long length, int budget, CancellationToken operationToken)
        : IMediaSource
    {
        private readonly SemaphoreSlim reader = new(1);
        private byte[] prefix = [];
        private long recorded;
        private long streamPosition;
        private long remaining = budget;
        public long Length => length;
        public ReadOnlyMemory<byte> RecordedPrefix => prefix.AsMemory(0, (int)recorded);

        public async ValueTask<ReadOnlyMemory<byte>> ReadAsync(long offset, int count, CancellationToken cancellationToken)
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, operationToken);
            cancellationToken = linked.Token;
            await reader.WaitAsync(cancellationToken);
            try
            {
                if (offset < 0 || count < 0 || offset > Length || count > Length - offset || count > remaining)
                    throw new MediaLimitExceededException("source bytes");
                remaining -= count;
                var bytes = new byte[count];
                var replayed = (int)Math.Min(count, Math.Max(0, recorded - offset));
                if (replayed > 0) prefix.AsSpan((int)offset, replayed).CopyTo(bytes);
                if (replayed < count)
                {
                    var tail = offset + replayed;
                    if (stream.CanSeek) stream.Position = tail;
                    else if (tail != streamPosition) throw new MediaLimitExceededException("source seek");
                    await stream.ReadExactlyAsync(bytes.AsMemory(replayed), cancellationToken);
                    streamPosition = tail + count - replayed;
                    // Only the contiguous prefix is kept; a gap cannot be replayed to extraction.
                    if (tail == recorded) Record(bytes.AsSpan(replayed));
                }
                return bytes;
            }
            finally { reader.Release(); }
        }

        private void Record(ReadOnlySpan<byte> data)
        {
            var required = (int)recorded + data.Length;
            if (prefix.Length < required) Array.Resize(ref prefix, required);
            data.CopyTo(prefix.AsSpan((int)recorded));
            recorded += data.Length;
        }
    }
}
