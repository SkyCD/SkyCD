using KnownPropertyKeys = SkyCD.SDK.Properties.KnownPropertyKeys;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using SkyCD.Plugin.Host.Exceptions;
using SkyCD.SDK.Plugins;
using SkyCD.SDK.Capabilities;
using SkyCD.SDK.Capabilities.Configuration;
using SkyCD.SDK.Capabilities.Media;
using SkyCD.SDK.Properties;
using SkyCD.Plugin.Host.Indexing;
using SkyCD.SDK.Capabilities.Indexing;

namespace SkyCD.Plugin.Host.Media;

public sealed record MediaProvider(string PluginId, string PluginVersion, IPluginCapability Capability)
{
    public int? PriorityOverride { get; init; } = MetadataPluginPriority.Read(Capability);
}

/// <summary>Runs only providers supplied by the existing enabled/compatible plugin pipeline.</summary>
public sealed partial class MediaExtensionManager
{
    private readonly MediaProvider[] providers;
    private readonly MediaExecutionLimits limits;
    private readonly SemaphoreSlim slots;
    private readonly ILogger<MediaExtensionManager>? logger;
    private Func<string?, string?> extensionMimeTypeResolver = BundledMimeTypes.Resolve;

    internal MetadataWorkQueue MetadataQueue { get; }

    public MetadataSuggestionsService Suggestions { get; }

    public MediaExtensionManager(IEnumerable<MediaProvider> providers, MediaExecutionLimits? limits = null,
        ILogger<MediaExtensionManager>? logger = null, MetadataWorkQueue? metadataQueue = null,
        Func<IEnumerable<IProvidesMetadataSuggestions>>? resolveSuggestions = null)
    {
        this.providers = providers.Where(IsMetadataProvider).ToArray();
        lookupProviders = new(() => SelectLookupProviders(this.providers));
        this.limits = limits ?? new MediaExecutionLimits();
        this.logger = logger;
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(this.limits.SourceBytes);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(this.limits.ArtifactBytes);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(this.limits.Concurrency);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(this.limits.TimeoutMilliseconds);
        slots = new SemaphoreSlim(this.limits.Concurrency);
        MetadataQueue = metadataQueue ?? new MetadataWorkQueue(this.limits.Concurrency);
        Suggestions = new MetadataSuggestionsService(MetadataQueue,
            resolveSuggestions ?? (() => this.providers.Select(provider => provider.Capability).OfType<IProvidesMetadataSuggestions>()),
            logger);
    }

    public bool HasMetadataProviders => providers.Any(IsMetadataProvider);

    /// <summary>Lets the host supply the active extension table, including configured and plugin formats.</summary>
    public void SetExtensionMimeTypeResolver(Func<string?, string?>? resolver) =>
        extensionMimeTypeResolver = resolver ?? BundledMimeTypes.Resolve;

    /// <summary>Allows a provider to read a complete file while preserving the other execution limits.</summary>
    public MediaExecutionLimits GetWholeFileReadLimits(long length) =>
        limits with { SourceBytes = Math.Max(limits.SourceBytes, length) };

    /// <summary>
    /// Runs the built-in host stages and matching plugin providers for one target. A per-call
    /// <paramref name="limits"/> override exists for explicit operations such as whole-file hashing, whose source
    /// budget and duration are set by the requested file rather than by the preview defaults. The
    /// <paramref name="input"/> supplies the file facts; the factory must return a new readable stream only when a
    /// provider reads bytes.
    /// </summary>
    public async Task<IReadOnlyList<MediaProviderResult>> ProcessAsync(MetadataTarget target,
        MetadataGatheringInput input, Func<CancellationToken, Task<Stream>>? openSource = null,
        IDictionary<string, object?>? properties = null, long length = 0,
        IProgress<MediaProgress>? progress = null, CancellationToken cancellationToken = default,
        MediaExecutionLimits? limits = null, MediaProviderSelection selection = MediaProviderSelection.Standard,
        IndexWorkItemSequence? indexing = null)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(input);
        var effective = limits ?? this.limits;
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(effective.SourceBytes);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(effective.ArtifactBytes);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(effective.TimeoutMilliseconds);

        var results = new List<MediaProviderResult>();
        var pipeline = new MetadataPipeline(MetadataQueue, properties ?? new PropertiesCollection());
        var stages = CreateBuiltInStages(target, input, openSource, length, progress, effective)
            .Concat(SelectProviders(selection, cancellationToken).Select(candidate =>
                CreateStage(candidate.Provider, candidate.Priority)));
        await pipeline.RunAsync(stages, cancellationToken).ConfigureAwait(false);
        pipeline.Commit();
        return results;

        MetadataStage CreateStage(MediaProvider provider, int priority) =>
            new(priority, async (editable, token) =>
            {
                var executed = await ExecuteAsync(provider, target, input, editable,
                    openSource, length, progress, token, effective, indexing is not null);
                if (executed is null) return;
                if (executed.PendingIndexItems is { } items)
                {
                    try
                    {
                        var indexed = await indexing!.IndexAsync(items, token).ConfigureAwait(false);
                        executed = executed with { IndexedItems = indexed, PendingIndexItems = null };
                    }
                    catch (OperationCanceledException) when (token.IsCancellationRequested)
                    {
                        throw;
                    }
                    catch (Exception exception)
                    {
                        PluginFailure.Publish(provider.Capability.GetType(), "index", exception);
                        return;
                    }
                }
                results.Add(executed);
            });
    }

    /// <summary>Runs only the built-in host metadata stages, without invoking any plugin provider.</summary>
    public async Task ProcessBuiltInsAsync(MetadataTarget target, MetadataGatheringInput input,
        IDictionary<string, object?> properties, long length = 0, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(properties);
        var pipeline = new MetadataPipeline(MetadataQueue, properties);
        await pipeline.RunAsync(CreateBuiltInStages(target, input, openSource: null, length, input.Progress, limits),
            cancellationToken).ConfigureAwait(false);
        pipeline.Commit();
    }

    private IEnumerable<MetadataStage> CreateBuiltInStages(MetadataTarget target, MetadataGatheringInput template,
        Func<CancellationToken, Task<Stream>>? openSource, long length, IProgress<MediaProgress>? progress,
        MediaExecutionLimits effective)
    {
        IMetadataGatherer[] gatherers = [new ConfigFileMimeTypeGatherer(), new ExtensionMimeTypeGatherer(extensionMimeTypeResolver)];
        foreach (var gatherer in gatherers)
        {
            yield return new MetadataStage(gatherer.GatheringPriority, async (snapshot, token) =>
            {
                using var input = CreateGatheringInput(template, snapshot, openSource, length, progress, effective, token);
                await MetadataGathererInput.GatherAsync(gatherer, target, snapshot, token, input).ConfigureAwait(false);
            });
        }
    }

    private async Task<MediaProviderResult?> ExecuteAsync(MediaProvider provider, MetadataTarget target,
        MetadataGatheringInput template, PropertiesCollectionSnapshot snapshot,
        Func<CancellationToken, Task<Stream>>? openSource, long length,
        IProgress<MediaProgress>? progress, CancellationToken cancellationToken, MediaExecutionLimits effective,
        bool includeIndexing)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(effective.TimeoutMilliseconds);
        var gatherer = (IMetadataGatherer)provider.Capability;
        var schemaId = provider.PluginId;
        Task<MediaProviderResult?>? operation = null;
        try
        {
            schemaId = gatherer.SourceId;
            if (logger?.IsEnabled(LogLevel.Debug) == true)
            {
                logger.LogDebug("Running media provider {PluginId} schema {SchemaId}.",
                    provider.PluginId, schemaId);
            }

            operation = RunAsync(provider, target, template, snapshot, openSource, length, progress,
                timeout.Token, effective, includeIndexing);
            var result = await operation.WaitAsync(timeout.Token).ConfigureAwait(false);
            timeout.Token.ThrowIfCancellationRequested();
            if (logger?.IsEnabled(LogLevel.Debug) == true)
            {
                logger.LogDebug("Media provider {PluginId} schema {SchemaId} finished (returned result: {HasResult}).",
                    provider.PluginId, schemaId, result is not null);
            }

            return result;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            if (operation is not null) Observe(operation);
            logger?.LogDebug("Media provider {PluginId} schema {SchemaId} was canceled.", provider.PluginId, schemaId);
            throw;
        }
        catch (Exception exception)
        {
            if (operation is not null) Observe(operation);
            var timedOut = timeout.IsCancellationRequested;
            if (timedOut) snapshot.Discard();
            var partial = timedOut ? null : ValidateProperties(snapshot.ReadWrites(),
                effective, allowPartial: true);
            if (partial is not null) snapshot.RestoreUncaptured(partial);
            logger?.LogWarning("Media provider {PluginId} schema {SchemaId} failed (timeout: {TimedOut}, exception: {ExceptionType}).",
                provider.PluginId, schemaId, timedOut, exception.GetType().Name);
            var itemName = template.Path is null ? null : Path.GetFileName(template.Path);
            PluginFailure.Publish(gatherer.GetType(), "media", exception, provider.PluginId,
                FirstLine(exception.Message), itemName);
            // Record the provider failure even for an optional preview. The cache treats a failed
            // refresh as "keep the previous capture", and callers tell a timed-out poster from a
            // stored one by this result. The dialog still collapses the published failure by
            // fingerprint, so a missing poster does not spam one error line per file.
            return new MediaProviderResult(provider.PluginId, provider.PluginVersion,
                gatherer.GetType().FullName!, partial, true, timedOut, FirstLine(exception.Message));
        }
    }

    private IEnumerable<(MediaProvider Provider, int Priority)> SelectProviders(
        MediaProviderSelection selection, CancellationToken cancellationToken)
    {
        var candidates = new List<(MediaProvider Provider, int Priority)>();
        foreach (var provider in providers)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var gatherer = (IMetadataGatherer)provider.Capability;
                if (IsSelected(gatherer, selection))
                {
                    candidates.Add((provider, EffectivePriority(provider, gatherer)));
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                PluginFailure.Publish(provider.Capability.GetType(), "media", exception);
            }
        }

        return candidates
            .OrderByDescending(candidate => candidate.Priority)
            .ThenBy(static candidate => candidate.Provider.PluginId, StringComparer.Ordinal)
            .ThenBy(static candidate => candidate.Provider.Capability.GetType().FullName, StringComparer.Ordinal);
    }

    private static int EffectivePriority(MediaProvider provider, IMetadataGatherer gatherer) =>
        provider.PriorityOverride ?? gatherer.GatheringPriority;

    private static bool IsMetadataProvider(MediaProvider provider) =>
        provider.Capability is IMetadataGatherer;

    private async Task<MediaProviderResult?> RunAsync(MediaProvider provider, MetadataTarget target,
        MetadataGatheringInput template, PropertiesCollectionSnapshot snapshot,
        Func<CancellationToken, Task<Stream>>? openSource, long length,
        IProgress<MediaProgress>? progress, CancellationToken token, MediaExecutionLimits limits,
        bool includeIndexing)
    {
        await slots.WaitAsync(token).ConfigureAwait(false);
        try
        {
            return await Task.Run<MediaProviderResult?>(async () =>
            {
                token.ThrowIfCancellationRequested();
                var queue = includeIndexing ? new WorkItemQueue() : null;
                try
                {
                    using var input = CreateGatheringInput(template, snapshot, openSource, length, progress, limits, token,
                        queue);
                    var gatherer = (IMetadataGatherer)provider.Capability;
                    var result = await MetadataGathererInput.GatherAsync(gatherer, target, snapshot, token, input).ConfigureAwait(false);
                    if (result is null) return null;
                    token.ThrowIfCancellationRequested();

                    var properties = ValidateProperties(snapshot.ReadWrites(), limits);
                    snapshot.RestoreUncaptured(properties);
                    var captured = new MediaProviderResult(provider.PluginId, provider.PluginVersion,
                        provider.Capability.GetType().FullName!, properties, false, false)
                    {
                        SourceId = gatherer.SourceId,
                        PendingIndexItems = queue?.CreateSet()
                    };
                    queue = null; // Ownership transfers to the indexing stage.
                    return captured;
                }
                finally
                {
                    if (queue is not null) await queue.DisposeAsync().ConfigureAwait(false);
                }
            }).ConfigureAwait(false);
        }
        finally
        {
            slots.Release();
        }
    }

    private static FileMetadataGatheringInput CreateGatheringInput(MetadataGatheringInput template,
        PropertiesCollectionSnapshot snapshot, Func<CancellationToken, Task<Stream>>? openSource, long length,
        IProgress<MediaProgress>? progress, MediaExecutionLimits limits, CancellationToken token,
        IIndexWorkItemQueue? queue = null)
    {
        var mimeType = MetadataGathererInput.Prepare(snapshot, token,
            (KnownPropertyKeys.MimeType, template.MimeType), ("Length", template.FileName is null ? null : length));
        return new FileMetadataGatheringInput(openSource ?? NoSourceStream, limits.SourceBytes, token)
        {
            FileName = template.FileName,
            GroupKey = template.GroupKey,
            Progress = progress ?? template.Progress,
            Path = template.Path,
            MimeType = mimeType,
            IndexSource = template.IndexSource,
            IndexQueue = queue ?? template.IndexQueue
        };
    }

    private static Task<Stream> NoSourceStream(CancellationToken token) =>
        Task.FromException<Stream>(new InvalidOperationException("The operation supplies no source stream."));

    private static bool IsSelected(IMetadataGatherer gatherer, MediaProviderSelection selection) => selection switch
    {
        MediaProviderSelection.Standard or MediaProviderSelection.StandardMetadata => !gatherer.IsOptIn,
        MediaProviderSelection.OptInOnly or MediaProviderSelection.OptInMetadata => gatherer.IsOptIn,
        _ => true
    };

    private static IReadOnlyDictionary<string, object> ValidateProperties(
        IReadOnlyDictionary<string, object> writes, MediaExecutionLimits limits, bool allowPartial = false)
    {
        var properties = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        long bytes = 0;
        foreach (var (key, value) in writes)
        {
            var valueBytes = value switch
            {
                string text => (long)Encoding.UTF8.GetByteCount(text),
                int or long or bool or DateTimeOffset => 32,
                double number when double.IsFinite(number) => 32,
                byte[] binary => binary.Length,
                _ => -1
            };
            if (string.IsNullOrWhiteSpace(key) || valueBytes < 0)
            {
                if (allowPartial) continue;
                throw new UnsupportedGatheredPropertyException(key);
            }

            var fieldBytes = Encoding.UTF8.GetByteCount(key) + valueBytes;
            if (fieldBytes > limits.ArtifactBytes - bytes)
            {
                if (allowPartial) continue;
                throw new MediaLimitExceededException("artifact bytes");
            }

            bytes += fieldBytes;
            properties.Add(key, value switch
            {
                int integer => (long)integer,
                byte[] data => (byte[])data.Clone(),
                _ => value
            });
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

    private static void Observe(Task<MediaProviderResult?> task) => _ = ObserveAsync(task);

    private static async Task ObserveAsync(Task<MediaProviderResult?> task)
    {
        try
        {
            var result = await task.ConfigureAwait(false);
            if (result?.PendingIndexItems is { } items) await items.DisposeAsync().ConfigureAwait(false);
        }
        catch { /* The failure is reported by the caller. */ }
    }
}
