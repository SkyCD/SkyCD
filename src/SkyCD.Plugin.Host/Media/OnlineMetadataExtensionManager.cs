using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using SkyCD.SDK.Plugins;
using SkyCD.SDK.Capabilities.Media;

namespace SkyCD.Plugin.Host.Media;

/// <summary>One online metadata source supplied by an enabled plugin.</summary>
public sealed record OnlineMetadataProvider(string PluginId, string PluginVersion,
    IMetadataGatherer Capability)
{
    internal IProvidesMetadataSuggestions? Suggestions => Capability as IProvidesMetadataSuggestions;

    public int Priority { get; init; } = MetadataPluginPriority.Read(Capability) ?? Capability.GatheringPriority;

    public string? RequiredSourceId { get; init; } =
        MetadataPluginPriority.ReadAssemblyMetadata(Capability, "SkyCD.OnlineMetadata.Requires");
}

/// <summary>
/// Host facade over every enabled online metadata source. Description generators depend on this aggregate
/// instead of instantiating site parsers: it recognizes owned hosts, runs the requested sources in priority
/// order, and isolates each source so one broken site cannot stop the others.
/// </summary>
public sealed class OnlineMetadataExtensionManager : ICatalogOnlineMetadataService
{
    private readonly OnlineMetadataProvider[] providers;
    private readonly OnlineMetadataProvider[] suggestionProviders;
    private readonly ILogger<OnlineMetadataExtensionManager>? logger;
    private readonly MetadataWorkQueue metadataQueue;

    public OnlineMetadataExtensionManager(IEnumerable<OnlineMetadataProvider> providers,
        ILogger<OnlineMetadataExtensionManager>? logger = null, MetadataWorkQueue? metadataQueue = null)
    {
        ArgumentNullException.ThrowIfNull(providers);
        this.logger = logger;
        this.metadataQueue = metadataQueue ?? new MetadataWorkQueue();
        var available = providers
            .Where(static provider => provider.Capability is not null)
            .Where(static provider => !string.IsNullOrWhiteSpace(provider.Capability.SourceId))
            .OrderByDescending(static provider => provider.Priority)
            .ThenBy(static provider => provider.PluginId, StringComparer.Ordinal)
            .ThenBy(static provider => provider.Capability.GetType().FullName, StringComparer.Ordinal)
            .DistinctBy(static provider => provider.Capability.SourceId, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        suggestionProviders = available.Where(static provider => provider.Suggestions is not null).ToArray();
        var admitted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var provider in available.Where(static provider => provider.RequiredSourceId is null))
            admitted.Add(provider.Capability.SourceId);

        bool changed;
        do
        {
            changed = false;
            foreach (var provider in available)
            {
                if (provider.RequiredSourceId is { } required && admitted.Contains(required))
                    changed |= admitted.Add(provider.Capability.SourceId);
            }
        } while (changed);

        this.providers = available.Where(provider => admitted.Contains(provider.Capability.SourceId)).ToArray();
    }

    /// <summary>True when at least one online metadata source is installed and enabled.</summary>
    public bool HasSources => providers.Length > 0;

    /// <summary>Source ids the host can serve right now, in a stable order.</summary>
    public IReadOnlyList<string> SourceIds =>
        providers.Select(static provider => provider.Capability.SourceId).ToArray();

    /// <summary>Known hosts of every available source, for recognizing a pasted source URL.</summary>
    public IReadOnlyList<string> KnownHosts => providers
        .SelectMany(static provider => provider.Capability.KnownHosts)
        .Where(static host => !string.IsNullOrWhiteSpace(host))
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .ToArray();

    public IReadOnlyList<IProvidesMetadataSuggestions> SuggestionProviders =>
        suggestionProviders.Select(static provider => provider.Suggestions!).ToArray();

    public async Task<IReadOnlyList<OnlineMetadataCandidate>> SuggestAsync(IProvidesMetadataSuggestions provider,
        string fileName, IReadOnlyDictionary<string, string> properties, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        try
        {
            return await provider.SuggestAsync(fileName, properties, timeout.Token).WaitAsync(timeout.Token).ConfigureAwait(false);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            logger?.LogWarning("Candidate suggestions from {SourceId} failed ({ExceptionType}).",
                provider.SourceId, exception.GetType().Name);
            return [];
        }
    }

    public Task<CatalogOnlineMetadataRun> FetchConfirmedAsync(IReadOnlyList<string> sourceIds,
        MetadataTarget target, string language, IReadOnlyDictionary<string, string> properties, CancellationToken cancellationToken) =>
        FetchAsync(suggestionProviders, sourceIds, target, language, properties, TimeSpan.FromSeconds(15), cancellationToken, null);

    public Task<CatalogOnlineMetadataRun> FetchAsync(IReadOnlyList<string> sourceIds,
        MetadataTarget target, string language, IReadOnlyDictionary<string, string> properties, TimeSpan timeout,
        CancellationToken cancellationToken, MetadataGatheringInput? file = null) =>
        FetchAsync(providers, sourceIds, target, language, properties, timeout, cancellationToken, file);

    private async Task<CatalogOnlineMetadataRun> FetchAsync(OnlineMetadataProvider[] available, IReadOnlyList<string> sourceIds,
        MetadataTarget target, string language, IReadOnlyDictionary<string, string> properties, TimeSpan timeout,
        CancellationToken cancellationToken, MetadataGatheringInput? file)
    {
        ArgumentNullException.ThrowIfNull(sourceIds);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(timeout, TimeSpan.Zero);

        var merged = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var results = new List<CatalogOnlineMetadataResult>();
        var collected = MetadataPipeline.CreateCollection(MetadataPropertyText.FromStrings(properties));
        var pipeline = new MetadataPipeline(metadataQueue, collected);

        var selected = sourceIds
            .Select(sourceId => available.FirstOrDefault(candidate =>
                string.Equals(candidate.Capability.SourceId, sourceId, StringComparison.OrdinalIgnoreCase)))
            .OfType<OnlineMetadataProvider>();
        await pipeline.RunAsync(selected.Select(provider => new MetadataStage(provider.Priority,
            (editable, token) => RunProviderAsync(provider, editable, token))), cancellationToken);

        pipeline.Commit();
        return new CatalogOnlineMetadataRun(merged, results) { CollectedProperties = MetadataPropertyText.ToStrings(collected) };

        async Task RunProviderAsync(OnlineMetadataProvider provider,
            PropertiesCollectionSnapshot snapshot, CancellationToken token)
        {
            var sourceId = provider.Capability.SourceId;
            logger?.LogInformation("Looking up online metadata using {SourceId} from {PluginId}.", sourceId, provider.PluginId);
            using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeoutSource.CancelAfter(timeout);
            var deadlineToken = timeoutSource.Token;
            var operation = Task.Run(() => OnlineMetadataLookup.FetchAsync(provider.Capability, target, language, file, snapshot,
                deadlineToken), deadlineToken);
            try
            {
                var result = await operation.WaitAsync(timeoutSource.Token).ConfigureAwait(false);
                timeoutSource.Token.ThrowIfCancellationRequested();
                if (result is null) return;
                results.Add(result);
                Merge(merged, OnlineMetadataLookup.ReadPublished(snapshot));
                logger?.LogInformation("Online metadata source {SourceId} returned {FactCount} facts.",
                    sourceId, result.Facts.Count);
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
                if (!timedOut) Merge(merged, OnlineMetadataLookup.ReadPublished(snapshot));
                results.Add(CatalogOnlineMetadataResult.Failure(provider.Capability.SourceId, null,
                    $"{exception.GetType().Name}: {exception.Message}"));
            }
        }
    }

    private static void Observe(Task task) => _ = task.ContinueWith(t => _ = t.Exception,
        CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);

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
