using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Plugins;
using SkyCD.SDK.Capabilities.Media;

namespace SkyCD.Plugin.Host.Media;

/// <summary>One online metadata source supplied by an enabled plugin.</summary>
public sealed record OnlineMetadataProvider(string PluginId, string PluginVersion,
    IOnlineMetadataSourceCapability Capability)
{
    public int Priority { get; init; } = int.TryParse(ReadMetadata(Capability, "Priority"),
        NumberStyles.Integer, CultureInfo.InvariantCulture, out var priority) ? priority : 0;

    public string? RequiredSourceId { get; init; } = ReadMetadata(Capability, "Requires");

    private static string? ReadMetadata(IOnlineMetadataSourceCapability capability, string name) =>
        capability?.GetType().Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(attribute => attribute.Key == $"SkyCD.OnlineMetadata.{name}")?.Value;
}

/// <summary>
/// Host facade over every enabled online metadata source. Description generators depend on this aggregate
/// instead of instantiating site parsers: it recognizes owned hosts, runs the requested sources in priority
/// order, and isolates each source so one broken site cannot stop the others.
/// </summary>
public sealed class OnlineMetadataExtensionManager : IOnlineMetadataService
{
    private readonly OnlineMetadataProvider[] providers;

    public OnlineMetadataExtensionManager(IEnumerable<OnlineMetadataProvider> providers)
    {
        ArgumentNullException.ThrowIfNull(providers);
        var available = providers
            .Where(static provider => provider.Capability is not null)
            .Where(static provider => !string.IsNullOrWhiteSpace(provider.Capability.SourceId))
            .OrderByDescending(static provider => provider.Priority)
            .ThenBy(static provider => provider.PluginId, StringComparer.Ordinal)
            .ThenBy(static provider => provider.Capability.GetType().FullName, StringComparer.Ordinal)
            .DistinctBy(static provider => provider.Capability.SourceId, StringComparer.OrdinalIgnoreCase)
            .ToArray();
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

    public async Task<OnlineMetadataRun> FetchAsync(IReadOnlyList<string> sourceIds,
        OnlineMetadataRequest request, TimeSpan timeout, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(sourceIds);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(timeout, TimeSpan.Zero);

        var merged = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var results = new List<OnlineMetadataResult>();

        var selected = sourceIds
            .Select(sourceId => providers.FirstOrDefault(candidate =>
                string.Equals(candidate.Capability.SourceId, sourceId, StringComparison.OrdinalIgnoreCase)))
            .OfType<OnlineMetadataProvider>()
            .OrderByDescending(static provider => provider.Priority);
        foreach (var provider in selected)
        {
            using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutSource.CancelAfter(timeout);
            try
            {
                var result = await provider.Capability.FetchAsync(request, timeoutSource.Token)
                    .WaitAsync(timeoutSource.Token).ConfigureAwait(false);
                if (result is null)
                {
                    results.Add(OnlineMetadataResult.Failure(provider.Capability.SourceId, null,
                        "the source returned no result"));
                    continue;
                }

                results.Add(result);
                if (result.Succeeded) Merge(merged, result.Facts);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                PluginFailure.Publish(provider.Capability.GetType(), "online-metadata", exception);
                results.Add(OnlineMetadataResult.Failure(provider.Capability.SourceId, null,
                    $"{exception.GetType().Name}: {exception.Message}"));
            }
        }

        return new OnlineMetadataRun(merged, results);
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
