using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Plugins;
using SkyCD.SDK.Capabilities.Catalog;

namespace SkyCD.Plugin.Host.Catalog;

/// <summary>
/// Host facade that runs every post-import hook in isolation, folding the resulting warnings together and
/// never letting one slow or failing plugin abort the import batch.
/// </summary>
public sealed class CatalogImportExtensionManager
{
    private readonly IReadOnlyList<ICatalogImportPluginCapability> _capabilities;
    private readonly TimeProvider _clock;

    public CatalogImportExtensionManager(IEnumerable<ICatalogImportPluginCapability> importCapabilities)
        : this(importCapabilities, TimeProvider.System)
    {
    }

    public CatalogImportExtensionManager(IEnumerable<ICatalogImportPluginCapability> importCapabilities, TimeProvider clock)
    {
        _capabilities = importCapabilities.ToList();
        _clock = clock;
    }

    public Task<CatalogImportResult> RunAsync(
        IReadOnlyList<CatalogRecord> entries,
        TimeSpan timeout,
        CancellationToken cancellationToken = default) =>
        RunAsync(entries, new Dictionary<string, System.Text.Json.JsonElement>(), timeout, cancellationToken);

    public Task<CatalogImportResult> RunAsync(
        IReadOnlyList<CatalogRecord> entries,
        IReadOnlyDictionary<string, System.Text.Json.JsonElement> metadata,
        TimeSpan timeout,
        CancellationToken cancellationToken = default) =>
        RunCoreAsync(entries, metadata, catalogId: null, timeout, cancellationToken);

    public Task<CatalogImportResult> RunAsync(
        IReadOnlyList<CatalogRecord> entries,
        IReadOnlyDictionary<string, System.Text.Json.JsonElement> metadata,
        string catalogId,
        TimeSpan timeout,
        CancellationToken cancellationToken = default) =>
        RunCoreAsync(entries, metadata, catalogId, timeout, cancellationToken);

    private async Task<CatalogImportResult> RunCoreAsync(
        IReadOnlyList<CatalogRecord> entries,
        IReadOnlyDictionary<string, System.Text.Json.JsonElement> metadata,
        string? catalogId,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        var warnings = new List<string>();
        var affected = 0;

        foreach (var capability in _capabilities)
        {
            cancellationToken.ThrowIfCancellationRequested();
            using var timeoutCts = new CancellationTokenSource(timeout, _clock);
            using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutCts.Token);
            try
            {
                var token = linkedCts.Token;
                // The callback can block before returning a task or continue after cancellation.
                var execution = Task.Run(() => catalogId is null
                    ? capability.OnCatalogImportedAsync(entries, metadata, token)
                    : capability.OnCatalogImportedAsync(entries, metadata, catalogId, token), token);
                _ = execution.ContinueWith(static task => _ = task.Exception, CancellationToken.None,
                    TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
                    TaskScheduler.Default);
                var outcome = await execution.WaitAsync(token).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                if (outcome is null)
                {
                    continue;
                }

                warnings.AddRange(outcome.Warnings);
                affected += outcome.AffectedEntries;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (OperationCanceledException exception) when (timeoutCts.IsCancellationRequested)
            {
                PluginFailure.Publish(capability.GetType(), "import", exception);
            }
            catch (Exception exception)
            {
                PluginFailure.Publish(capability.GetType(), "import", exception);
            }
        }

        return new CatalogImportResult(warnings, affected);
    }
}
