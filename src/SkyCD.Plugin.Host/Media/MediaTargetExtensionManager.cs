using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Plugins;
using SkyCD.SDK.Capabilities.Media;

namespace SkyCD.Plugin.Host.Media;

public sealed record MediaTargetProvider(string PluginId, string PluginVersion, IMediaTargetMetadataCapability Capability)
{
    public MediaTargetProvider(string pluginId, string pluginVersion, IMetadataGatherer gatherer)
        : this(pluginId, pluginVersion, new MetadataTargetAdapter(gatherer))
    {
        ImplementationType = gatherer.GetType();
        PriorityOverride = MetadataPluginPriority.Read(gatherer);
    }

    internal Type ImplementationType { get; } = Capability.GetType();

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
    private readonly Func<string, IReadOnlyDictionary<string, string?>>? settingsResolver;

    public MediaTargetExtensionManager(IEnumerable<MediaTargetProvider> providers,
        Func<string, IReadOnlyDictionary<string, string?>>? settingsResolver = null, MetadataWorkQueue? metadataQueue = null)
    {
        ArgumentNullException.ThrowIfNull(providers);
        this.providers = providers.ToArray();
        this.settingsResolver = settingsResolver;
        this.metadataQueue = metadataQueue ?? new MetadataWorkQueue();
    }

    public bool HasProviders => providers.Length > 0;

    public async Task<IReadOnlyList<MediaTargetProviderCapture>> CaptureAsync(MediaTarget target,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(target);

        var captures = new List<MediaTargetProviderCapture>();
        var pipeline = new MetadataPipeline(metadataQueue, target.Facts?.Where(pair => pair.Value is not null)
            .Select(pair => new KeyValuePair<string, string>(pair.Key, pair.Value!)));
        await pipeline.RunAsync(OrderedProviders(cancellationToken).Select(candidate =>
            new MetadataStage(candidate.Priority, (editable, token) => CaptureProviderAsync(candidate.Provider, editable, token))),
            cancellationToken).ConfigureAwait(false);
        return captures;

        async Task<Action<MetadataProperties>?> CaptureProviderAsync(MediaTargetProvider provider,
            Dictionary<string, string> editable, CancellationToken token)
        {
            var facts = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
            if (target.Facts is not null)
            {
                foreach (var (key, value) in target.Facts)
                    if (value is null) facts[key] = null;
            }
            foreach (var (key, value) in editable) facts[key] = value;

            var providerTarget = target with
            {
                Settings = ResolveSettings(provider.PluginId),
                Facts = facts.Count == 0 && target.Facts is null ? null : facts
            };
            try
            {
                if (!provider.Capability.Supports(providerTarget)) return null;

                var result = await GatherTargetAsync(provider, providerTarget, editable, token).ConfigureAwait(false);
                if (result is not { Succeeded: true }) return null;

                var capture = result.TargetCapture;
                if (capture is not null)
                {
                    captures.Add(new MediaTargetProviderCapture(provider.PluginId, provider.PluginVersion,
                        provider.ImplementationType.FullName ?? provider.PluginId, capture));
                }

                return properties =>
                {
                    properties.Merge(capture?.Values);
                    properties.Merge(result.Facts);
                };
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                PluginFailure.Publish(provider.ImplementationType, "media-target", exception);
                return null;
            }
        }
    }

    private static async Task<MetadataGatheringResult?> GatherTargetAsync(MediaTargetProvider provider,
        MediaTarget target, Dictionary<string, string> editable, CancellationToken token)
    {
        if (provider.Capability is MetadataTargetAdapter adapter)
            return await adapter.GatherAsync(target, editable, token).ConfigureAwait(false);

        var capture = await provider.Capability.CaptureAsync(target, progress: null, token).ConfigureAwait(false);
        return capture is null
            ? null
            : MetadataGatheringResult.Success(provider.PluginId, null, NoFacts) with { TargetCapture = capture };
    }

    private static readonly IReadOnlyDictionary<string, string> NoFacts = new Dictionary<string, string>();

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
                var descriptor = provider.Capability.Descriptor;
                candidates.Add((provider, provider.PriorityOverride ?? descriptor.Priority));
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
