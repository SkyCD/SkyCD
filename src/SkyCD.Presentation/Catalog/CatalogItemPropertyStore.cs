using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Threading;
using SkyCD.Database.CouchbaseLite;
using SkyCD.Documents.Collections;
using SkyCD.Documents.Repository;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.SDK.Services;

namespace SkyCD.Presentation.Catalog;

internal sealed class CatalogItemPropertyStore(OpenCatalogState catalog, Func<MainWindowViewModel> resolveViewModel)
{
    internal Task<ICatalogItemProperty?> OpenAsync(string pluginId, string entryId, string name,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(entryId);
        cancellationToken.ThrowIfCancellationRequested();
        var key = CatalogItemPropertyKey.ForPlugin(pluginId, name);
        var generation = catalog.Generation;
        if (catalog.Repository is not { } repository)
        {
            return Task.FromResult<ICatalogItemProperty?>(null);
        }

        return Task.FromResult(DatabaseGate.Run<ICatalogItemProperty?>(repository.Collection.Database, () =>
        {
            if (!IsCurrent(repository, generation) || repository.Get(entryId) is not { } entry)
            {
                return null;
            }

            return new Snapshot(this, repository, generation, entryId, key, entry.Properties.GetValueOrDefault(key) as string);
        }));
    }

    private bool IsCurrent(CatalogDocumentRepository repository, int generation) =>
        catalog.Generation == generation && ReferenceEquals(catalog.Repository, repository);

    private sealed class Snapshot(CatalogItemPropertyStore store, CatalogDocumentRepository repository,
        int generation, string entryId, string key, string? original) : ICatalogItemProperty
    {
        public string? Value => original;

        public async Task<bool> TrySetAsync(string? value, CancellationToken cancellationToken = default)
        {
            if (Application.Current is null || Dispatcher.UIThread.CheckAccess())
            {
                return Save(value, cancellationToken);
            }

            return await Dispatcher.UIThread.InvokeAsync(() => Save(value, cancellationToken),
                DispatcherPriority.Normal, cancellationToken);
        }

        private bool Save(string? value, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!store.IsCurrent(repository, generation))
            {
                return false;
            }

            var viewModel = store.ResolveViewModel();
            var changed = false;
            var accepted = DatabaseGate.Run(repository.Collection.Database, () =>
            {
                if (!store.IsCurrent(repository, generation) || !viewModel.CanWriteLiveSources(repository) ||
                    repository.Get(entryId) is not { } entry ||
                    !Equals(entry.Properties.GetValueOrDefault(key), original))
                {
                    return false;
                }

                if (string.Equals(original, value, StringComparison.Ordinal))
                {
                    return true;
                }

                var properties = new PropertiesCollection(entry.Properties);
                if (value is null)
                {
                    properties.Remove(key);
                }
                else
                {
                    properties[key] = value;
                }

                repository.Save(entry.Id, entry.WithProperties(properties));
                changed = true;
                return true;
            });
            if (changed)
            {
                viewModel.RefreshAfterPluginItemPropertyEdit(repository, generation);
            }

            return accepted;
        }
    }

    private MainWindowViewModel ResolveViewModel() => resolveViewModel();
}
