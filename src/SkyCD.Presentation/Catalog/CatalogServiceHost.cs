using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Couchbase;
using SkyCD.Documents.Enum;
using SkyCD.Plugin.Runtime.Security;
using SkyCD.Presentation.Exceptions;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Capabilities;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.SDK.Capabilities.Sources;
using SkyCD.SDK.Services;

namespace SkyCD.Presentation.Catalog;

/// <summary>Owns the catalog services and live source registrations exposed by the desktop host.</summary>
public sealed class CatalogServiceHost(OpenCatalogState catalog, Func<MainWindowViewModel> resolveViewModel,
    Action<Type, Exception> reportFailure)
{
    private readonly CatalogSnapshotReader snapshots = new(catalog);
    private readonly CatalogRecordReplacement replacement = new(catalog);
    private readonly SemaphoreSlim synchronization = new(1, 1);
    private readonly Dictionary<string, ActiveSource> activeSources = new(StringComparer.Ordinal);

    public ICatalogService ForPlugin(string pluginId) => new PluginCatalogService(this, pluginId);

    internal async Task CreateSourceFolderAsync(ILiveSource selectedSource, string catalogPath, string? parentId,
        string name, string folderType,
        IReadOnlyDictionary<string, string?> settings, string? physicalRoot,
        IReadOnlyCollection<(string PluginId, ILiveSource Source)> sources, CancellationToken cancellationToken)
    {
        var matches = sources.Where(source => source.Source.SupportedFolderTypes.Contains(folderType, StringComparer.Ordinal))
            .ToArray();
        if (matches.Length > 1)
        {
            throw new LiveSourceTypeConflictException(folderType);
        }

        if (matches is not [var match] || !ReferenceEquals(match.Source, selectedSource))
        {
            throw new SourceRecordImportException();
        }

        var secretProperties = new HashSet<string>((selectedSource as IHasSecretProperties)?.SecretPropertiesNames ?? [],
            StringComparer.OrdinalIgnoreCase);
        await resolveViewModel().CreateLiveSourceFolderAsync(catalogPath, parentId, name, folderType, settings, secretProperties,
            physicalRoot, cancellationToken).ConfigureAwait(false);
        await SynchronizeAsync(sources).ConfigureAwait(false);
    }

    internal async Task ReplaceDocumentsAsync(IAsyncEnumerable<CatalogRecord> records,
        IReadOnlyCollection<(string PluginId, ILiveSource Source)> sources, CancellationToken cancellationToken)
    {
        await replacement.ReplaceAsync(records, cancellationToken).ConfigureAwait(false);
        await SynchronizeAsync(sources).ConfigureAwait(false);
    }

    public async Task SynchronizeAsync(IReadOnlyCollection<(string PluginId, ILiveSource Source)> sources)
    {
        await synchronization.WaitAsync().ConfigureAwait(false);
        try
        {
            var repository = catalog.Repository;
            var generation = catalog.Generation;
            var candidates = sources.SelectMany(source => source.Source.SupportedFolderTypes
                    .Distinct(StringComparer.Ordinal)
                    .Select(type => (Type: type, source.PluginId, source.Source)))
                .ToLookup(source => source.Type, StringComparer.Ordinal);
            if (candidates.Count == 0 && activeSources.Count == 0)
            {
                return;
            }

            var expected = new Dictionary<string, (CatalogRecord Folder, string PluginId, ILiveSource Source)>(
                StringComparer.Ordinal);

            if (repository is not null && catalog.Path is { } path &&
                string.Equals(path, resolveViewModel().WritableSourceCatalogPath, StringComparison.Ordinal))
            {
                var folders = DatabaseGate.Run(repository.Collection.Database, () =>
                    repository.GetAll()
                        .Where(entry => entry.Type == CatalogDocumentType.Folder &&
                                        !MainWindowViewModel.IsPausedCaptureFolder(entry) &&
                                        entry.Properties.ContainsKey(CatalogRecordProjection.SourceTypeProperty))
                        .ToArray());
                foreach (var folder in folders)
                {
                    if (folder.Properties.GetValueOrDefault(CatalogRecordProjection.SourceTypeProperty) is not string type)
                    {
                        continue;
                    }

                    var matches = candidates[type].ToArray();
                    if (matches is [var match])
                    {
                        try
                        {
                            expected.Add(folder.Id,
                                (CatalogRecordProjection.Read(folder, readSourceConfiguration: true), match.PluginId, match.Source));
                        }
                        catch (SourceRecordImportException exception)
                        {
                            reportFailure(match.Source.GetType(), exception);
                        }
                    }
                    else if (matches.Length > 1)
                    {
                        reportFailure(typeof(CatalogServiceHost), new LiveSourceTypeConflictException(type));
                    }
                }
            }

            var stale = activeSources
                .Where(entry => !entry.Value.Token.IsCurrent ||
                                !expected.TryGetValue(entry.Key, out var next) ||
                                !ReferenceEquals(next.Source, entry.Value.Source))
                .ToArray();
            foreach (var (id, source) in stale)
            {
                source.Token.Revoke();
                activeSources.Remove(id);
            }

            foreach (var (_, source) in stale)
            {
                try
                {
                    await source.Source.UnregisterAsync(source.Token, CancellationToken.None).ConfigureAwait(false);
                }
                catch (Exception exception)
                {
                    reportFailure(source.Source.GetType(), exception);
                }
            }

            if (repository is null)
            {
                return;
            }

            foreach (var (id, (folder, pluginId, source)) in expected)
            {
                if (activeSources.ContainsKey(id) || catalog.Generation != generation)
                {
                    continue;
                }

                var protectedSource = source as IHasSecretProperties;
                var token = new LiveCatalogRegistration(pluginId, id, folder.SourceType!, repository, generation,
                    catalog, protectedSource?.SecretPropertiesNames ?? []);
                try
                {
                    await CatalogPropertyProtection.RunForPluginPropertiesAsync(protectedSource, async () =>
                    {
                        await source.RegisterAsync(folder, token, CancellationToken.None).ConfigureAwait(false);
                        return true;
                    }).ConfigureAwait(false);
                    activeSources.Add(id, new ActiveSource(source, token));
                }
                catch (Exception exception)
                {
                    token.Revoke();
                    reportFailure(source.GetType(), exception);
                }
            }
        }
        finally
        {
            synchronization.Release();
        }
    }

    private sealed record ActiveSource(ILiveSource Source, LiveCatalogRegistration Token);

    private sealed class PluginCatalogService(CatalogServiceHost host, string pluginId) : ICatalogService
    {
        public string? OpenedCatalogPath => host.OpenedCatalogPath;

        public IAsyncEnumerable<CatalogRecord> ReadDocumentsAsync(CancellationToken cancellationToken = default) =>
            host.snapshots.Read(cancellationToken);

        public Task ReplaceDocumentsAsync(IAsyncEnumerable<CatalogRecord> documents,
            CancellationToken cancellationToken = default) =>
            Task.FromException(new UnauthorizedAccessException("Replacing the catalog is reserved for the host."));

        public Task UpsertAsync(ICatalogMediaToken token, CatalogRecord record,
            CancellationToken cancellationToken = default) =>
            host.ResolveViewModel().UpsertLiveSourceRecordAsync(Validate(token), record, cancellationToken);

        public Task DeleteAsync(ICatalogMediaToken token, string sourceRecordId,
            CancellationToken cancellationToken = default) =>
            host.ResolveViewModel().DeleteLiveSourceRecordAsync(Validate(token), sourceRecordId, cancellationToken);

        private LiveCatalogRegistration Validate(ICatalogMediaToken token) =>
            token is LiveCatalogRegistration registration && registration.IsCurrent &&
            string.Equals(registration.PluginId, pluginId, StringComparison.Ordinal)
                ? registration
                : throw new InvalidCatalogMediaTokenException();
    }

    private string? OpenedCatalogPath => catalog.Path;

    private MainWindowViewModel ResolveViewModel() => resolveViewModel();
}
