using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Plugins;
using SkyCD.SDK.Capabilities;
using SkyCD.SDK.Capabilities.Indexing;
using SkyCD.SDK.Capabilities.Media;
using SkyCD.Plugin.Host.Media;

namespace SkyCD.Plugin.Host.Indexing;

/// <summary>One extra source that was indexed, with every provider result captured for it.</summary>
public sealed record IndexedWorkItem(string Name, long SizeBytes, DateTimeOffset? ModifiedUtc,
    IReadOnlyList<MediaProviderResult> Results);

/// <summary>
/// Runs the registered work-item providers for one source and then the existing metadata providers over
/// every item they contribute. Provider-owned item sets are disposed after their results are copied, so
/// temporary files never outlive indexing, including on failure or cancellation.
/// </summary>
public sealed class IndexWorkItemSequence
{
    private readonly MediaExtensionManager media;
    private readonly IPluginCapability[] providers;

    public IndexWorkItemSequence(MediaExtensionManager media, IEnumerable<IPluginCapability> providers)
    {
        this.media = media ?? throw new ArgumentNullException(nameof(media));
        this.providers = (providers ?? []).Where(static provider => provider is IIndexWorkItemProvider ||
                provider is IMetadataGatherer gatherer && gatherer.Scopes.HasFlag(MetadataGatheringScope.Index))
            .OrderByDescending(provider => MetadataPluginPriority.Read(provider) ?? 0)
            .ThenBy(provider => provider.GetType().FullName, StringComparer.Ordinal)
            .ToArray();
    }

    /// <summary>Gets whether a plugin can contribute entries for a source.</summary>
    public bool HasWorkItemProviders => providers.Length > 0;

    /// <summary>Indexes every item contributed for <paramref name="request"/>; contributes nothing when no provider matches.</summary>
    public async Task<IReadOnlyList<IndexedWorkItem>> ProcessAsync(IndexWorkItemRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var indexed = new List<IndexedWorkItem>();
        foreach (var provider in providers)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var set = await media.MetadataQueue.EnqueueAsync(MetadataPluginPriority.Read(provider) ?? 0,
                token => GetWorkItemsAsync(provider, request, token), cancellationToken).ConfigureAwait(false);
            if (set is null)
            {
                continue;
            }

            await using (set.ConfigureAwait(false))
            {
                foreach (var item in set.Items)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var mediaItem = new MediaItem(Path.GetExtension(item.Name), ConfigFileContentType.Detect(item.Name), item.SizeBytes);
                    var results = media.ResolveProviders(mediaItem, MediaProviderSelection.StandardMetadata).Count == 0
                        ? []
                        : await media.ProcessAsync(mediaItem, item.OpenSource, cancellationToken: cancellationToken,
                            selection: MediaProviderSelection.StandardMetadata).ConfigureAwait(false);
                    indexed.Add(new IndexedWorkItem(item.Name, item.SizeBytes, item.ModifiedUtc, results));
                }
            }
        }

        return indexed;
    }

    private static async Task<IndexWorkItemSet?> GetWorkItemsAsync(IPluginCapability provider,
        IndexWorkItemRequest request, CancellationToken cancellationToken)
    {
        try
        {
            if (provider is IMetadataGatherer gatherer && gatherer.Scopes.HasFlag(MetadataGatheringScope.Index))
            {
                var target = request.SourcePath is { } path && Path.IsPathFullyQualified(path)
                    ? MetadataTarget.FilePath(path)
                    : MetadataTarget.Text(request.FileName);
                var queue = new WorkItemQueue();
                try
                {
                    var input = new MetadataGatheringInput { IndexSource = request, IndexQueue = queue };
                    var result = await MetadataGathererInput.GatherAsync(gatherer, target,
                        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase), cancellationToken, input)
                        .ConfigureAwait(false);
                    if (result is { Succeeded: true })
                        return queue.CreateSet();
                }
                catch
                {
                    await queue.DisposeAsync().ConfigureAwait(false);
                    throw;
                }

                await queue.DisposeAsync().ConfigureAwait(false);
                return null;
            }

            return await ((IIndexWorkItemProvider)provider).GetWorkItemsAsync(request, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            PluginFailure.Publish(provider.GetType(), "index", exception);
            return null;
        }
    }

    private sealed class WorkItemQueue : IIndexWorkItemQueue, IAsyncDisposable
    {
        private readonly List<IndexWorkItemSet> sets = [];

        public void Enqueue(IndexWorkItemSet items) => sets.Add(items);

        public IndexWorkItemSet CreateSet() => new(sets.SelectMany(set => set.Items).ToArray(), DisposeAsync);

        public async ValueTask DisposeAsync()
        {
            foreach (var set in sets)
                await set.DisposeAsync().ConfigureAwait(false);
        }
    }
}
