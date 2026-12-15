using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Threading;
using SkyCD.Database.CouchbaseLite;
using SkyCD.Documents.Collections;
using SkyCD.Documents.Repository;
using SkyCD.Core.Catalog;
using SkyCD.Plugin.Runtime.Security;
using KnownPropertyKeys = SkyCD.SDK.Properties.KnownPropertyKeys;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Services;

namespace SkyCD.Presentation.Catalog;

internal sealed class CatalogItemPropertyStore(OpenCatalogState catalog, Func<MainWindowViewModel> resolveViewModel,
    Func<IReadOnlySet<string>>? resolveSecretNames)
{
    internal Task<ICatalogItemProperty?> OpenAsync(string entryId, string name,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(entryId);
        cancellationToken.ThrowIfCancellationRequested();
        var key = ValidateTextProperty(name, resolveSecretNames?.Invoke());
        var generation = catalog.Generation;
        if (catalog.Repository is not { } repository)
        {
            return Task.FromResult<ICatalogItemProperty?>(null);
        }

        return Task.FromResult(DatabaseGate.Run<ICatalogItemProperty?>(repository.Collection.Database, () =>
        {
            if (!IsCurrent(repository, generation) || repository.Get(entryId) is not { } entry ||
                !IsEditableText(entry.Properties.GetValueOrDefault(key)))
            {
                return null;
            }

            return new Snapshot(this, repository, generation, entryId, key, entry.Properties.GetValueOrDefault(key) as string);
        }));
    }

    internal static string ValidateTextProperty(string name, IReadOnlySet<string>? secretNames)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (!char.IsAsciiLetterLower(name[0]) ||
            name.Any(character => !char.IsAsciiLetterLower(character) && !char.IsAsciiDigit(character) && character != '_'))
        {
            throw new ArgumentException("Expected a lower snake case property name.", nameof(name));
        }

        if (name == KnownPropertyKeys.FullName || InternetSourceRefreshSettings.IsCredentialStorageProperty(name) ||
            secretNames?.Contains(name) == true)
        {
            throw new ArgumentException("The catalog property is protected by the host.", nameof(name));
        }

        return name;
    }

    private static bool IsEditableText(object? value) =>
        value is null || value is string && !CatalogPropertyProtection.IsEncrypted(value);

    internal Func<CatalogQueryPlan, IReadOnlyDictionary<string, string?>, CancellationToken, Task<int>> BindQueryUpdate()
    {
        var generation = catalog.Generation;
        var repository = catalog.Repository;
        return async (plan, values, cancellationToken) =>
        {
            if (Application.Current is null || Dispatcher.UIThread.CheckAccess())
            {
                return Update(repository, generation, plan, values, cancellationToken);
            }

            return await Dispatcher.UIThread.InvokeAsync(
                () => Update(repository, generation, plan, values, cancellationToken),
                DispatcherPriority.Normal, cancellationToken);
        };
    }

    private int Update(CatalogDocumentRepository? repository, int generation, CatalogQueryPlan plan,
        IReadOnlyDictionary<string, string?> values, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (repository is null || !IsCurrent(repository, generation))
        {
            return 0;
        }

        var viewModel = ResolveViewModel();
        var database = repository.Collection.Database;
        var matched = 0;
        var changed = false;
        DatabaseGate.Run(database, () =>
        {
            if (!IsCurrent(repository, generation) || !viewModel.CanWriteLiveSources(repository))
            {
                return;
            }

            DatabaseGate.InBatch(database, () =>
            {
                using var query = plan.CreateQuery(repository.Collection,
                    $"doc AS {CatalogDocumentRepository.QueryResultName}", ordered: false);
                using var results = query.Execute();
                foreach (var entry in repository.ReadQueryResults(results, cancellationToken))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (values.Keys.Any(key => !IsEditableText(entry.Properties.GetValueOrDefault(key))))
                    {
                        continue;
                    }

                    matched++;
                    var properties = new PropertiesCollection(entry.Properties);
                    var entryChanged = false;
                    foreach (var (key, value) in values)
                    {
                        if (Equals(properties.GetValueOrDefault(key), value))
                        {
                            continue;
                        }

                        if (value is null)
                        {
                            properties.Remove(key);
                        }
                        else
                        {
                            properties[key] = value;
                        }

                        entryChanged = true;
                    }

                    if (entryChanged)
                    {
                        repository.Save(entry.Id, entry.WithProperties(properties));
                        changed = true;
                    }
                }

                cancellationToken.ThrowIfCancellationRequested();
            });
        });

        if (changed)
        {
            viewModel.RefreshAfterPluginItemPropertyEdit(repository, generation);
        }

        return matched;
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
