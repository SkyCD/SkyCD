using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using SkyCD.SDK.Properties;
using SkyCD.SDK.Plugins;
using SkyCD.SDK.Capabilities.Media;

namespace SkyCD.Plugin.Host.Media;

public sealed partial class MediaExtensionManager
{
    private readonly Lazy<MediaProvider[]> lookupProviders;

    private static MediaProvider[] SelectLookupProviders(IEnumerable<MediaProvider> providers) => providers
        .Where(static provider => !string.IsNullOrWhiteSpace(Gatherer(provider).SourceId))
        .OrderByDescending(Priority)
        .ThenBy(static provider => provider.PluginId, StringComparer.Ordinal)
        .ThenBy(static provider => provider.Capability.GetType().FullName, StringComparer.Ordinal)
        .DistinctBy(static provider => Gatherer(provider).SourceId, StringComparer.OrdinalIgnoreCase)
        .ToArray();

    /// <summary>Source ids for a general lookup, in a stable order.</summary>
    public IReadOnlyList<string> SourceIds =>
        LookupSources(includeOptIn: false).Select(static source => source.SourceId).ToArray();

    public IEnumerable<IMetadataGatherer> LookupSources(bool includeOptIn) =>
        lookupProviders.Value.Select(Gatherer).Where(source => includeOptIn || !source.IsOptIn);

    public bool CanRequestField(string key)
    {
        using var input = new MetadataGatheringInput { RequestedPropertyKeys = [key] };
        return LookupSources(includeOptIn: true).Any(source => source.IsOptIn && CanGather(source));

        bool CanGather(IMetadataGatherer source)
        {
            try
            {
                return source.IsSupported(input);
            }
            catch (Exception exception)
            {
                PluginFailure.Publish(source.GetType(), "metadata-selection", exception);
                return false;
            }
        }
    }

    public async Task<(IReadOnlyDictionary<string, string> Facts, IReadOnlyList<MetadataGatheringResult> Results,
        IReadOnlyDictionary<string, string> CollectedProperties)> FetchAsync(IReadOnlyList<string> sourceIds,
        MetadataTarget target, string language, IReadOnlyDictionary<string, string> properties, TimeSpan timeout,
        CancellationToken cancellationToken, MetadataGatheringInput? file = null,
        IReadOnlyDictionary<string, IReadOnlyList<ReadOnlyMemory<byte>>>? artifacts = null, IReadOnlyList<string>? requestedPropertyKeys = null,
        bool throwOnFailure = false)
    {
        ArgumentNullException.ThrowIfNull(sourceIds);
        ArgumentNullException.ThrowIfNull(target);
        if (timeout != Timeout.InfiniteTimeSpan)
            ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(timeout, TimeSpan.Zero);

        var merged = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var results = new List<MetadataGatheringResult>();
        var collected = MetadataPipeline.CreateCollection(MetadataPropertyText.FromStrings(properties));
        var pipeline = new MetadataPipeline(MetadataQueue, collected);

        var selected = sourceIds
            .Select(sourceId => lookupProviders.Value.FirstOrDefault(candidate =>
                string.Equals(Gatherer(candidate).SourceId, sourceId, StringComparison.OrdinalIgnoreCase)))
            .OfType<MediaProvider>();
        await pipeline.RunAsync(selected.Select(provider => new MetadataStage(Priority(provider),
            (editable, token) => RunProviderAsync(provider, editable, token))), cancellationToken, background: true);

        pipeline.Commit();
        return (merged, results, MetadataPropertyText.ToStrings(collected));

        async Task RunProviderAsync(MediaProvider provider,
            PropertiesCollectionSnapshot snapshot, CancellationToken token)
        {
            var sourceId = Gatherer(provider).SourceId;
            logger?.LogInformation("Looking up metadata using {SourceId} from {PluginId}.", sourceId, provider.PluginId);
            using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeoutSource.CancelAfter(timeout);
            var deadlineToken = timeoutSource.Token;
            var operation = Task.Run(() => GatherLookupAsync(Gatherer(provider), snapshot, deadlineToken), deadlineToken);
            try
            {
                var result = await operation.WaitAsync(timeoutSource.Token).ConfigureAwait(false);
                timeoutSource.Token.ThrowIfCancellationRequested();
                if (result is null) return;
                results.Add(result);
                var published = MetadataPropertyText.ToStrings(snapshot.ReadWrites());
                Merge(merged, published);
                logger?.LogInformation("Metadata source {SourceId} returned {FactCount} facts.",
                    sourceId, published.Count);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                Observe(operation);
                logger?.LogInformation("Metadata lookup using {SourceId} was canceled.", sourceId);
                throw;
            }
            catch (Exception exception)
            {
                Observe(operation);
                var timedOut = timeoutSource.IsCancellationRequested;
                if (timedOut) snapshot.Discard();
                logger?.LogWarning("Metadata lookup using {SourceId} failed (timeout: {TimedOut}, exception: {ExceptionType}).",
                    sourceId, timedOut, exception.GetType().Name);
                PluginFailure.Publish(provider.Capability.GetType(), "online-metadata", exception);
                if (throwOnFailure) throw new MetadataGatheringFailedException(provider.PluginId, sourceId, exception);
                if (!timedOut) Merge(merged, MetadataPropertyText.ToStrings(snapshot.ReadWrites()));
            }
        }

        async Task<MetadataGatheringResult?> GatherLookupAsync(IMetadataGatherer gatherer,
            PropertiesCollectionSnapshot snapshot, CancellationToken token)
        {
            var mimeType = MetadataGathererInput.Prepare(snapshot, token,
                ("Language", language), (KnownPropertyKeys.MimeType, file?.MimeType),
                ("Length", file?.Stream.CanSeek == true ? file.Stream.Length : null));
            var location = target.Kind is MetadataTargetKind.FilePath or MetadataTargetKind.Url ? target.Value : null;
            using var input = file is null
                ? new MetadataGatheringInput
                {
                    Path = location,
                    MimeType = mimeType,
                    RequestedPropertyKeys = requestedPropertyKeys ?? [],
                    Artifacts = artifacts ?? ReadOnlyDictionary<string, IReadOnlyList<ReadOnlyMemory<byte>>>.Empty
                }
                : new MetadataGatheringInput(file.Stream)
                {
                    Path = file.Path ?? location,
                    MimeType = mimeType,
                    FileName = file.FileName,
                    RequestedPropertyKeys = requestedPropertyKeys ?? [],
                    Artifacts = artifacts ?? ReadOnlyDictionary<string, IReadOnlyList<ReadOnlyMemory<byte>>>.Empty
                };
            return await MetadataGathererInput.GatherAsync(gatherer, target, snapshot, token, input)
                .ConfigureAwait(false);
        }
    }

    private static IMetadataGatherer Gatherer(MediaProvider provider) => (IMetadataGatherer)provider.Capability;

    private static int Priority(MediaProvider provider) =>
        provider.PriorityOverride ?? Gatherer(provider).GatheringPriority;

    /// <summary>Copies facts under first-wins precedence so an earlier source is never overwritten.</summary>
    private static void Merge(Dictionary<string, string> merged, IReadOnlyDictionary<string, string> facts)
    {
        foreach (var (key, value) in facts)
        {
            if (string.IsNullOrWhiteSpace(key) || string.IsNullOrWhiteSpace(value) || merged.ContainsKey(key))
                continue;
            merged[key] = value;
        }
    }
}
