using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Core.Catalog.Persistence;
using SkyCD.Core.Catalog.Scope;
using Avalonia;
using Avalonia.Threading;
using SkyCD.Database.CouchbaseLite;
using SkyCD.Documents;
using SkyCD.Documents.Collections;
using SkyCD.Documents.Repository;
using SkyCD.Plugin.Runtime.Security;
using SkyCD.SDK.Database.Catalog.Items;
using KnownPropertyKeys = SkyCD.SDK.Database.Catalog.Properties.KnownPropertyKeys;
using SkyCD.Presentation.ViewModels;

namespace SkyCD.Presentation.Catalog;

internal sealed class CatalogItemPropertyStore(OpenCatalogState catalog, Func<MainWindowViewModel> resolveViewModel,
    Func<IReadOnlySet<string>>? resolveSecretNames, Func<Task<bool>>? ensurePassword)
{
    internal static string ValidateTextProperty(string name, IReadOnlySet<string>? secretNames)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        var segments = name.Split('.');
        if (segments.Any(segment => segment.Length == 0 || !char.IsAsciiLetterLower(segment[0]) ||
                segment.Any(character => !char.IsAsciiLetterLower(character) && !char.IsAsciiDigit(character) && character != '_')))
        {
            throw new ArgumentException("Expected lower snake case property name segments separated by dots.", nameof(name));
        }

        if (name == KnownPropertyKeys.FullName || InternetSourceRefreshSettings.IsCredentialStorageProperty(name) ||
            secretNames?.Contains(name) == true)
        {
            throw new ArgumentException("The catalog property is protected by the host.", nameof(name));
        }

        return name;
    }

    internal Func<CatalogItem, CatalogDocumentRepository, int, CatalogItem> BindItemSave(Action verifyAvailable, string pluginId) =>
        (item, repository, generation) => BindItem(item, repository, generation, verifyAvailable, pluginId);

    internal CatalogItem BindItem(CatalogItem item, CatalogDocumentRepository repository, int generation,
        Action? verifyAvailable = null, string? pluginId = null)
    {
        var save = CatalogItemSave.Create(item, repository, generation, catalog, resolveSecretNames,
            ensurePassword, verifyAvailable,
            canWrite: repository => ResolveViewModel().CanWriteLiveSources(repository),
            afterSave: (repository, generation) =>
                ResolveViewModel().RefreshAfterPluginItemPropertyEdit(repository, generation));
        return item.BindSave((current, cancellationToken) => SaveOnUiAsync(save, current, cancellationToken, pluginId,
            CatalogTransactions.IsActiveFor(repository.Collection.Database),
            IsCurrent(repository, generation) ? ResolveViewModel().CapturePropertiesTabUndoRecorder(repository, generation) : null));
    }

    private static async Task SaveOnUiAsync(CatalogItemSave save, CatalogItem item,
        CancellationToken cancellationToken, string? pluginId, bool inTransaction,
        Action<CatalogDocument, PropertiesCollection>? recordChanges)
    {
        if (inTransaction || Application.Current is null || Dispatcher.UIThread.CheckAccess())
        {
            await SaveAsync();
            return;
        }

        var pending = await Dispatcher.UIThread.InvokeAsync(
            SaveAsync, DispatcherPriority.Normal, cancellationToken);
        await pending;

        async Task SaveAsync()
        {
            using var actor = pluginId is null ? null : ActionLogStore.BeginPluginAction(pluginId);
            await save.SaveAsync(item, cancellationToken, recordChanges);
        }
    }

    internal Func<CatalogQueryPlan, IReadOnlyDictionary<string, object?>, CancellationToken, Task<int>> BindQueryUpdate(string pluginId)
    {
        var generation = catalog.Generation;
        var repository = catalog.Repository;
        return async (plan, values, cancellationToken) =>
        {
            var recordChanges = repository is not null && IsCurrent(repository, generation)
                ? ResolveViewModel().CapturePropertiesTabUndoRecorder(repository, generation) : null;
            if (repository is not null && CatalogTransactions.IsActiveFor(repository.Collection.Database) ||
                Application.Current is null || Dispatcher.UIThread.CheckAccess())
            {
                return await ApplyAsync(plan, values, cancellationToken, recordChanges);
            }

            var pending = await Dispatcher.UIThread.InvokeAsync(
                () => ApplyAsync(plan, values, cancellationToken, recordChanges), DispatcherPriority.Normal, cancellationToken);
            return await pending;
        };

        async Task<int> ApplyAsync(CatalogQueryPlan plan, IReadOnlyDictionary<string, object?> values,
            CancellationToken cancellationToken, Action<CatalogDocument, PropertiesCollection>? recordChanges)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (repository is null || !IsCurrent(repository, generation))
            {
                return 0;
            }

            if (ensurePassword is not null && resolveSecretNames?.Invoke() is { } secretNames &&
                values.Any(property => CatalogPropertyProtection.HasPlaintextSecretField(property.Key, property.Value, secretNames)) &&
                !await ensurePassword())
            {
                return 0;
            }

            using var actor = ActionLogStore.BeginPluginAction(pluginId);
            return Update(repository, generation, plan, values, cancellationToken, recordChanges);
        }
    }

    private int Update(CatalogDocumentRepository? repository, int generation, CatalogQueryPlan plan,
        IReadOnlyDictionary<string, object?> values, CancellationToken cancellationToken,
        Action<CatalogDocument, PropertiesCollection>? recordChanges)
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
        var edits = new List<(CatalogDocument Updated, PropertiesCollection Previous)>();
        CatalogTransactions.Run(database, () =>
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
                    if (values.Keys.Any(key => IsLocked(key, entry.Properties.GetValueOrDefault(key))))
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
                        var updated = entry.WithProperties(properties);
                        repository.Save(entry.Id, updated);
                        if (recordChanges is not null) edits.Add((updated, entry.Properties));
                        changed = true;
                    }
                }

                cancellationToken.ThrowIfCancellationRequested();
            });
        });

        if (recordChanges is not null)
        {
            foreach (var edit in edits)
                CatalogTransactions.AfterCommit(database, () => recordChanges(edit.Updated, edit.Previous));
        }
        else if (changed)
        {
            CatalogTransactions.AfterCommit(database, () => viewModel.RefreshAfterPluginItemPropertyEdit(repository, generation));
        }

        return matched;
    }

    private static bool IsLocked(string key, object? value) =>
        CatalogPropertyProtection.IsEncrypted(value) ||
        CatalogPropertyProtection.ContainsEncryptedField(key, value) &&
        !CatalogPropertyProtection.CanUnlock([new(key, value)], CatalogPropertyProtection.CatalogPassword);

    private bool IsCurrent(CatalogDocumentRepository repository, int generation) =>
        catalog.Generation == generation && ReferenceEquals(catalog.Repository, repository);

    private MainWindowViewModel ResolveViewModel() => resolveViewModel();
}
