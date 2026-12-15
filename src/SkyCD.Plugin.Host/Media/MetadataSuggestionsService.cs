using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using SkyCD.SDK.Capabilities.Media;

namespace SkyCD.Plugin.Host.Media;

public sealed class MetadataSuggestionsService
{
    private readonly MediaExtensionManager manager;
    private readonly ILogger? logger;

    internal MetadataSuggestionsService(MediaExtensionManager manager, ILogger? logger)
    {
        this.manager = manager;
        this.logger = logger;
    }

    public IReadOnlyList<IProvidesMetadataSuggestions> Providers =>
        manager.ProvidersWithSuggestions.Select(static provider => (IProvidesMetadataSuggestions)provider.Capability).ToArray();

    public Task<IReadOnlyList<OnlineMetadataCandidate>> SuggestAsync(IProvidesMetadataSuggestions provider,
        string fileName, IReadOnlyDictionary<string, string> properties, CancellationToken cancellationToken)
    {
        var registered = manager.ProvidersWithSuggestions.FirstOrDefault(candidate => ReferenceEquals(candidate.Capability, provider));
        var priority = registered is not null ? MediaExtensionManager.Priority(registered)
            : MetadataPluginPriority.Read(provider) ?? provider.GatheringPriority;
        return manager.MetadataQueue.EnqueueAsync(priority, SuggestCoreAsync, cancellationToken, background: true);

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
}
