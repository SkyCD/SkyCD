using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Plugins;
using SkyCD.SDK.Capabilities;
using SkyCD.SDK.Capabilities.Media;
using SkyCD.Plugin.Host.Indexing;

namespace SkyCD.Plugin.Host.Media;

public sealed record MediaTargetProvider(string PluginId, string PluginVersion, IMetadataGatherer Capability)
{
    internal Type ImplementationType => Capability.GetType();

    public int? PriorityOverride { get; init; } = MetadataPluginPriority.Read(Capability);
}

/// <summary>
/// Runs only providers supplied by the existing enabled/compatible plugin pipeline. Each provider receives
/// the settings persisted through its plugin configuration and is asked only for media it supports; a
/// failing provider is isolated and reported, and never breaks the surrounding scan.
/// </summary>
public sealed class MediaTargetExtensionManager : IMediaTargetMetadataProvider
{
    private static readonly IReadOnlyDictionary<string, string?> NoSettings =
        new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);

    private readonly MediaTargetProvider[] providers;
    private readonly MetadataWorkQueue metadataQueue;
    private readonly IndexWorkItemSequence workItems;
    private readonly Func<string, IReadOnlyDictionary<string, string?>>? settingsResolver;
    private readonly Func<string, IPluginCapability, string?>? settingsApplier;

    public MediaTargetExtensionManager(IEnumerable<MediaTargetProvider> providers,
        Func<string, IReadOnlyDictionary<string, string?>>? settingsResolver = null, MetadataWorkQueue? metadataQueue = null,
        IndexWorkItemSequence? workItems = null, Func<string, IPluginCapability, string?>? settingsApplier = null)
    {
        ArgumentNullException.ThrowIfNull(providers);
        this.providers = providers.ToArray();
        this.settingsResolver = settingsResolver;
        this.settingsApplier = settingsApplier;
        this.metadataQueue = metadataQueue ?? new MetadataWorkQueue();
        this.workItems = workItems ?? new IndexWorkItemSequence(new MediaExtensionManager(
            this.providers.Select(provider => new MediaProvider(provider.PluginId, provider.PluginVersion, provider.Capability)),
            metadataQueue: this.metadataQueue), []);
    }

    public bool HasProviders => providers.Length > 0;

    public Task<IReadOnlyList<MediaTargetProviderCapture>> CapturePropertiesAsync(MediaTarget target,
        CancellationToken cancellationToken) =>
        CaptureAsync(target, includeIndexing: false, cancellationToken);

    public Task<IReadOnlyList<MediaTargetProviderCapture>> CaptureAsync(MediaTarget target,
        CancellationToken cancellationToken) =>
        CaptureAsync(target, includeIndexing: true, cancellationToken);

    private async Task<IReadOnlyList<MediaTargetProviderCapture>> CaptureAsync(MediaTarget target,
        bool includeIndexing, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(target);
        ApplySettings();

        var captures = new List<MediaTargetProviderCapture>();
        var pipeline = new MetadataPipeline(metadataQueue, MetadataPipeline.CreateCollection(target.Facts?.Where(pair => pair.Value is not null)
            .Select(pair => new KeyValuePair<string, object>(pair.Key, pair.Value!))));
        await pipeline.RunAsync(OrderedProviders(cancellationToken).Select(candidate =>
            new MetadataStage(candidate.Priority, (editable, token) => CaptureProviderAsync(candidate.Provider, editable, token))),
            cancellationToken).ConfigureAwait(false);
        pipeline.Commit();
        return captures;

        async Task CaptureProviderAsync(MediaTargetProvider provider,
            PropertiesCollectionSnapshot snapshot, CancellationToken token)
        {
            var facts = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
            if (target.Facts is not null)
            {
                foreach (var (key, value) in target.Facts)
                    if (value is null) facts[key] = null;
            }
            foreach (var (key, value) in MetadataPropertyText.ToStrings(snapshot)) facts[key] = value;

            var providerTarget = target with
            {
                Settings = ResolveSettings(provider.PluginId),
                Facts = facts.Count == 0 && target.Facts is null ? null : facts
            };
            await using var queue = includeIndexing ? new WorkItemQueue() : null;
            try
            {
                var result = await MetadataTargetAdapter.GatherAsync(provider.Capability, providerTarget, snapshot, queue, token)
                    .ConfigureAwait(false);
                if (result is null) return;

                var gatherer = provider.Capability;
                var capture = new MediaRootOutput(gatherer.SourceId);
                var indexed = queue is null ? [] : await workItems.IndexAsync(queue.CreateSet(), token).ConfigureAwait(false);
                captures.Add(new MediaTargetProviderCapture(provider.PluginId, provider.PluginVersion,
                    provider.ImplementationType.FullName ?? provider.PluginId, capture)
                {
                    IndexedItems = indexed,
                    Properties = snapshot.ReadWrites()
                });
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                PluginFailure.Publish(provider.ImplementationType, "media-target", exception);
            }
        }
    }

    private void ApplySettings()
    {
        if (settingsApplier is null)
        {
            return;
        }

        foreach (var provider in providers)
        {
            try
            {
                settingsApplier(provider.PluginId, provider.Capability);
            }
            catch (Exception exception)
            {
                PluginFailure.Publish(provider.ImplementationType, "media-target-settings", exception);
            }
        }
    }

    private IReadOnlyDictionary<string, string?> ResolveSettings(string pluginId)
    {
        if (settingsResolver is null)
        {
            return NoSettings;
        }

        try
        {
            return settingsResolver(pluginId) ?? NoSettings;
        }
        catch (Exception exception)
        {
            // A configuration store problem must not stop the capture; the plugin's defaults still apply.
            PluginFailure.Publish(typeof(MediaTargetExtensionManager), "media-target-settings", exception);
            return NoSettings;
        }
    }

    private IEnumerable<(MediaTargetProvider Provider, int Priority)> OrderedProviders(CancellationToken cancellationToken)
    {
        var candidates = new List<(MediaTargetProvider Provider, int Priority)>();
        foreach (var provider in providers)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                candidates.Add((provider, provider.PriorityOverride ?? provider.Capability.GatheringPriority));
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                PluginFailure.Publish(provider.ImplementationType, "media-target", exception);
            }
        }

        return candidates
            .OrderByDescending(static candidate => candidate.Priority)
            .ThenBy(static candidate => candidate.Provider.PluginId, StringComparer.Ordinal)
            .ThenBy(static candidate => candidate.Provider.ImplementationType.FullName, StringComparer.Ordinal);
    }
}
