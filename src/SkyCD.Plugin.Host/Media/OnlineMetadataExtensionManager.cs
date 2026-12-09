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
    IOnlineMetadataSourceCapability Capability)
{
    public OnlineMetadataProvider(string pluginId, string pluginVersion, IMetadataGatherer gatherer)
        : this(pluginId, pluginVersion, new MetadataGathererAdapter(gatherer))
    {
        Suggestions = gatherer as IProvidesMetadataSuggestions;
        ImplementationType = gatherer.GetType();
        Priority = MetadataPluginPriority.Read(gatherer) ?? 0;
        RequiredSourceId = MetadataPluginPriority.ReadAssemblyMetadata(gatherer, "SkyCD.OnlineMetadata.Requires");
    }

    internal IProvidesMetadataSuggestions? Suggestions { get; }

    internal Type ImplementationType { get; } = Capability.GetType();

    public int Priority { get; init; } = MetadataPluginPriority.Read(Capability) ?? 0;

    public string? RequiredSourceId { get; init; } =
        MetadataPluginPriority.ReadAssemblyMetadata(Capability, "SkyCD.OnlineMetadata.Requires");
}

/// <summary>
/// Host facade over every enabled online metadata source. Description generators depend on this aggregate
/// instead of instantiating site parsers: it recognizes owned hosts, runs the requested sources in priority
/// order, and isolates each source so one broken site cannot stop the others.
/// </summary>
public sealed class OnlineMetadataExtensionManager : IOnlineMetadataService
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
            .ThenBy(static provider => provider.ImplementationType.FullName, StringComparer.Ordinal)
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

    public Task<OnlineMetadataRun> FetchConfirmedAsync(IReadOnlyList<string> sourceIds,
        OnlineMetadataRequest request, CancellationToken cancellationToken) =>
        FetchAsync(suggestionProviders, sourceIds, request, TimeSpan.FromSeconds(15), cancellationToken);

    public Task<OnlineMetadataRun> FetchAsync(IReadOnlyList<string> sourceIds,
        OnlineMetadataRequest request, TimeSpan timeout, CancellationToken cancellationToken) =>
        FetchAsync(providers, sourceIds, request, timeout, cancellationToken);

    private async Task<OnlineMetadataRun> FetchAsync(OnlineMetadataProvider[] available, IReadOnlyList<string> sourceIds,
        OnlineMetadataRequest request, TimeSpan timeout, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(sourceIds);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(timeout, TimeSpan.Zero);

        var merged = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var results = new List<OnlineMetadataResult>();
        var pipeline = new MetadataPipeline(metadataQueue, MetadataProperties.FromStrings(request.Properties), merged);

        var selected = sourceIds
            .Select(sourceId => available.FirstOrDefault(candidate =>
                string.Equals(candidate.Capability.SourceId, sourceId, StringComparison.OrdinalIgnoreCase)))
            .OfType<OnlineMetadataProvider>();
        await pipeline.RunAsync(selected.Select(provider => new MetadataStage(provider.Priority,
            (editable, token) => RunProviderAsync(provider, editable, token))), cancellationToken);

        return new OnlineMetadataRun(merged, results) { CollectedProperties = MetadataProperties.ToStrings(pipeline.CollectedProperties) };

        async Task<Action<MetadataProperties>?> RunProviderAsync(OnlineMetadataProvider provider,
            Dictionary<string, object> editable, CancellationToken token)
        {
            var sourceId = provider.Capability.SourceId;
            logger?.LogInformation("Looking up online metadata using {SourceId} from {PluginId}.", sourceId, provider.PluginId);
            using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeoutSource.CancelAfter(timeout);
            try
            {
                var requestProperties = MetadataProperties.ToStrings(editable);
                var result = await provider.Capability.FetchAsync(request with { Properties = requestProperties }, timeoutSource.Token)
                    .WaitAsync(timeoutSource.Token).ConfigureAwait(false);
                if (result is null)
                {
                    logger?.LogWarning("Online metadata source {SourceId} returned no result.", sourceId);
                    results.Add(OnlineMetadataResult.Failure(sourceId, null, "the source returned no result"));
                    return null;
                }

                results.Add(result);
                if (result.Succeeded)
                {
                    logger?.LogInformation("Online metadata source {SourceId} returned {FactCount} facts.",
                        sourceId, result.Facts.Count);
                    editable.Clear();
                    foreach (var (key, value) in requestProperties) editable[key] = value;
                    return properties =>
                    {
                        Merge(merged, result.Facts);
                        properties.Merge(result.Facts);
                    };
                }

                logger?.LogWarning("Online metadata source {SourceId} reported a lookup failure.", sourceId);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                logger?.LogInformation("Online metadata lookup using {SourceId} was canceled.", sourceId);
                throw;
            }
            catch (Exception exception)
            {
                logger?.LogWarning("Online metadata lookup using {SourceId} failed (timeout: {TimedOut}, exception: {ExceptionType}).",
                    sourceId, timeoutSource.IsCancellationRequested, exception.GetType().Name);
                PluginFailure.Publish(provider.ImplementationType, "online-metadata", exception);
                results.Add(OnlineMetadataResult.Failure(provider.Capability.SourceId, null,
                    $"{exception.GetType().Name}: {exception.Message}"));
            }
            return null;
        }
    }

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
