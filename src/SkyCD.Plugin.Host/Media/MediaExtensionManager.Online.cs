using System;
using System.Collections.Generic;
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
    private readonly Lazy<(MediaProvider[] Sources, MediaProvider[] Suggestions)> onlineSelection;

    private MediaProvider[] OnlineProviders => onlineSelection.Value.Sources;
    private MediaProvider[] ProvidersWithSuggestions => onlineSelection.Value.Suggestions;

    private static (MediaProvider[] Sources, MediaProvider[] Suggestions) SelectOnlineProviders(
        IEnumerable<MediaProvider> providers)
    {
        var available = providers
            .Where(static provider => !string.IsNullOrWhiteSpace(Gatherer(provider).SourceId))
            .OrderByDescending(Priority)
            .ThenBy(static provider => provider.PluginId, StringComparer.Ordinal)
            .ThenBy(static provider => provider.Capability.GetType().FullName, StringComparer.Ordinal)
            .DistinctBy(static provider => Gatherer(provider).SourceId, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        var suggestions = available.Where(static provider => provider.Capability is IProvidesMetadataSuggestions).ToArray();
        var admitted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var provider in available.Where(static provider => provider.RequiredSourceId is null))
            admitted.Add(Gatherer(provider).SourceId);

        bool changed;
        do
        {
            changed = false;
            foreach (var provider in available)
            {
                if (provider.RequiredSourceId is { } required && admitted.Contains(required))
                    changed |= admitted.Add(Gatherer(provider).SourceId);
            }
        } while (changed);

        return (available.Where(provider => admitted.Contains(Gatherer(provider).SourceId)).ToArray(), suggestions);
    }

    /// <summary>True when at least one online metadata source is installed and enabled.</summary>
    public bool HasSources => OnlineProviders.Length > 0;

    /// <summary>Source ids the host can serve right now, in a stable order.</summary>
    public IReadOnlyList<string> SourceIds =>
        OnlineProviders.Select(static provider => Gatherer(provider).SourceId).ToArray();

    /// <summary>Known hosts of every available source, for recognizing a pasted source URL.</summary>
    public IReadOnlyList<string> KnownHosts => OnlineProviders
        .SelectMany(static provider => Gatherer(provider).KnownHosts)
        .Where(static host => !string.IsNullOrWhiteSpace(host))
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .ToArray();

    public IReadOnlyList<IProvidesMetadataSuggestions> SuggestionProviders =>
        ProvidersWithSuggestions.Select(static provider => (IProvidesMetadataSuggestions)provider.Capability).ToArray();

    public Task<IReadOnlyList<OnlineMetadataCandidate>> SuggestAsync(IProvidesMetadataSuggestions provider,
        string fileName, IReadOnlyDictionary<string, string> properties, CancellationToken cancellationToken)
    {
        var registered = ProvidersWithSuggestions.FirstOrDefault(candidate => ReferenceEquals(candidate.Capability, provider));
        var priority = registered is not null ? Priority(registered)
            : MetadataPluginPriority.Read(provider) ?? provider.GatheringPriority;
        return MetadataQueue.EnqueueAsync(priority, SuggestCoreAsync, cancellationToken, background: true);

        async Task<IReadOnlyList<OnlineMetadataCandidate>> SuggestCoreAsync(CancellationToken token)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromSeconds(15));
            try
            {
                return await provider.SuggestAsync(fileName, properties, timeout.Token).WaitAsync(timeout.Token).ConfigureAwait(false);
            }
            catch (Exception exception) when (!token.IsCancellationRequested)
            {
                logger?.LogWarning("Candidate suggestions from {SourceId} failed ({ExceptionType}).",
                    provider.SourceId, exception.GetType().Name);
                return [];
            }
        }
    }

    public Task<(IReadOnlyDictionary<string, string> Facts, IReadOnlyList<MetadataGatheringResult> Results,
        IReadOnlyDictionary<string, string> CollectedProperties)> FetchConfirmedAsync(IReadOnlyList<string> sourceIds,
        MetadataTarget target, string language, IReadOnlyDictionary<string, string> properties, CancellationToken cancellationToken) =>
        FetchAsync(ProvidersWithSuggestions, sourceIds, target, language, properties, TimeSpan.FromSeconds(15), cancellationToken, null);

    public Task<(IReadOnlyDictionary<string, string> Facts, IReadOnlyList<MetadataGatheringResult> Results,
        IReadOnlyDictionary<string, string> CollectedProperties)> FetchAsync(IReadOnlyList<string> sourceIds,
        MetadataTarget target, string language, IReadOnlyDictionary<string, string> properties, TimeSpan timeout,
        CancellationToken cancellationToken, MetadataGatheringInput? file = null) =>
        FetchAsync(OnlineProviders, sourceIds, target, language, properties, timeout, cancellationToken, file);

    private async Task<(IReadOnlyDictionary<string, string> Facts, IReadOnlyList<MetadataGatheringResult> Results,
        IReadOnlyDictionary<string, string> CollectedProperties)> FetchAsync(MediaProvider[] available, IReadOnlyList<string> sourceIds,
        MetadataTarget target, string language, IReadOnlyDictionary<string, string> properties, TimeSpan timeout,
        CancellationToken cancellationToken, MetadataGatheringInput? file)
    {
        ArgumentNullException.ThrowIfNull(sourceIds);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(timeout, TimeSpan.Zero);

        var merged = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var results = new List<MetadataGatheringResult>();
        var collected = MetadataPipeline.CreateCollection(MetadataPropertyText.FromStrings(properties));
        var pipeline = new MetadataPipeline(MetadataQueue, collected);

        var selected = sourceIds
            .Select(sourceId => available.FirstOrDefault(candidate =>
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
            logger?.LogInformation("Looking up online metadata using {SourceId} from {PluginId}.", sourceId, provider.PluginId);
            using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeoutSource.CancelAfter(timeout);
            var deadlineToken = timeoutSource.Token;
            var operation = Task.Run(() => GatherOnlineAsync(Gatherer(provider), snapshot, deadlineToken), deadlineToken);
            try
            {
                var result = await operation.WaitAsync(timeoutSource.Token).ConfigureAwait(false);
                timeoutSource.Token.ThrowIfCancellationRequested();
                if (result is null) return;
                results.Add(result);
                var published = MetadataPropertyText.ToStrings(snapshot.ReadWrites());
                Merge(merged, published);
                logger?.LogInformation("Online metadata source {SourceId} returned {FactCount} facts.",
                    sourceId, published.Count);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                Observe(operation);
                logger?.LogInformation("Online metadata lookup using {SourceId} was canceled.", sourceId);
                throw;
            }
            catch (Exception exception)
            {
                Observe(operation);
                var timedOut = timeoutSource.IsCancellationRequested;
                if (timedOut) snapshot.Discard();
                logger?.LogWarning("Online metadata lookup using {SourceId} failed (timeout: {TimedOut}, exception: {ExceptionType}).",
                    sourceId, timedOut, exception.GetType().Name);
                PluginFailure.Publish(provider.Capability.GetType(), "online-metadata", exception);
                if (!timedOut) Merge(merged, MetadataPropertyText.ToStrings(snapshot.ReadWrites()));
            }
        }

        async Task<MetadataGatheringResult?> GatherOnlineAsync(IMetadataGatherer gatherer,
            PropertiesCollectionSnapshot snapshot, CancellationToken token)
        {
            var mimeType = MetadataGathererInput.Prepare(snapshot, token,
                ("Language", language), (KnownPropertyKeys.MimeType, file?.MimeType),
                ("Length", file?.Stream.CanSeek == true ? file.Stream.Length : null));
            var location = target.Kind is MetadataTargetKind.FilePath or MetadataTargetKind.Url ? target.Value : null;
            using var input = file is null
                ? new MetadataGatheringInput { Path = location, MimeType = mimeType }
                : new MetadataGatheringInput(file.Stream)
                {
                    Path = file.Path ?? location,
                    MimeType = mimeType,
                    FileName = file.FileName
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
