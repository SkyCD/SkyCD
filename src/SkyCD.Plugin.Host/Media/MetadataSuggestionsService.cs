using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using SkyCD.SDK.Scanning.Metadata.Gathering;
using SkyCD.SDK.Scanning.Metadata.Suggestions;

namespace SkyCD.Plugin.Host.Media;

public sealed class MetadataSuggestionsService
{
    private readonly MetadataWorkQueue queue;
    private readonly Func<IEnumerable<IMetadataSuggestionsCapability>> resolveProviders;
    private readonly ILogger? logger;

    internal MetadataSuggestionsService(MetadataWorkQueue queue,
        Func<IEnumerable<IMetadataSuggestionsCapability>> resolveProviders, ILogger? logger)
    {
        this.queue = queue;
        this.resolveProviders = resolveProviders;
        this.logger = logger;
    }

    public IReadOnlyList<IMetadataSuggestionsCapability> Providers =>
        resolveProviders().Distinct<IMetadataSuggestionsCapability>(ReferenceEqualityComparer.Instance).ToArray();

    public async Task<IReadOnlyList<(IMetadataSuggestionsCapability Provider, IReadOnlyList<MetadataSuggestion> Candidates)>>
        SuggestAsync(string fileName, string? mimeType, IReadOnlyDictionary<string, string> properties,
            CancellationToken cancellationToken, Func<IMetadataSuggestionsCapability, bool>? include = null)
    {
        var matches = await Task.WhenAll(Providers.Where(provider => include?.Invoke(provider) ?? true)
            .Select(provider => SuggestIfSupportedAsync(provider, fileName, mimeType, properties, cancellationToken)))
            .ConfigureAwait(false);
        return matches.Where(match => match.HasValue).Select(match => match.GetValueOrDefault()).ToArray();
    }

    private async Task<(IMetadataSuggestionsCapability Provider, IReadOnlyList<MetadataSuggestion> Candidates)?>
        SuggestIfSupportedAsync(IMetadataSuggestionsCapability provider, string fileName, string? mimeType,
            IReadOnlyDictionary<string, string> properties, CancellationToken cancellationToken)
    {
        var supported = false;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            // A suggestion uses catalog facts and does not open a file stream.
            using var input = new MetadataGatheringInput { MimeType = mimeType };
            supported = provider.IsSupported(input);
            if (!supported)
                return null;

            var priority = MetadataPluginPriority.Read(provider) ?? provider.GatheringPriority;
            var candidates = await queue.EnqueueAsync(priority, async token =>
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                timeout.CancelAfter(TimeSpan.FromSeconds(15));
                return await provider.SuggestAsync(fileName, properties, timeout.Token)
                    .WaitAsync(timeout.Token).ConfigureAwait(false);
            }, cancellationToken, background: true).ConfigureAwait(false);
            return (provider, candidates);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            logger?.LogWarning("Candidate suggestions from {SourceId} failed ({ExceptionType}).",
                provider.SourceId, exception.GetType().Name);
            return supported ? (provider, []) : null;
        }
    }
}
