using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Core.Catalog.FileFormats;
using SkyCD.Core.Catalog.Persistence;
using SkyCD.Core.Catalog.Writing;
using Couchbase.Lite;
using SkyCD.Core.Catalog.Exceptions;
using SkyCD.Database.CouchbaseLite;
using SkyCD.Documents;
using SkyCD.Documents.Repository;
using SkyCD.Plugin.Runtime.Security;
using SkyCD.Presentation.Exceptions;
using SkyCD.SDK.Database.Catalog.Items;
using DocumentProperties = SkyCD.Documents.Collections.PropertiesCollection;
using ItemProperties = SkyCD.SDK.Database.Catalog.Properties.PropertiesCollection;

namespace SkyCD.Presentation.Catalog;

internal sealed class CatalogItemSave
{
    private readonly CatalogDocumentRepository repository;
    private readonly int generation;
    private readonly OpenCatalogState catalog;
    private readonly Func<IReadOnlySet<string>>? resolveSecretNames;
    private readonly Func<Task<bool>>? ensurePassword;
    private readonly Action? verifyAvailable;
    private readonly Func<CatalogDocumentRepository, bool>? canWrite;
    private readonly Action<CatalogDocumentRepository, int>? afterSave;
    private readonly Dictionary<string, CapturedValue> baseline;

    private CatalogItemSave(ItemProperties properties, CatalogDocumentRepository repository, int generation,
        OpenCatalogState catalog, Func<IReadOnlySet<string>>? resolveSecretNames,
        Func<Task<bool>>? ensurePassword, Action? verifyAvailable,
        Func<CatalogDocumentRepository, bool>? canWrite,
        Action<CatalogDocumentRepository, int>? afterSave)
    {
        this.repository = repository;
        this.generation = generation;
        this.catalog = catalog;
        this.resolveSecretNames = resolveSecretNames;
        this.ensurePassword = ensurePassword;
        this.verifyAvailable = verifyAvailable;
        this.canWrite = canWrite;
        this.afterSave = afterSave;
        baseline = Capture(properties);
    }

    internal static CatalogItemSave Create(CatalogItem item, CatalogDocumentRepository repository, int generation,
        OpenCatalogState catalog, Func<IReadOnlySet<string>>? resolveSecretNames,
        Func<Task<bool>>? ensurePassword, Action? verifyAvailable = null,
        Func<CatalogDocumentRepository, bool>? canWrite = null,
        Action<CatalogDocumentRepository, int>? afterSave = null) =>
        new(item.Properties, repository, generation, catalog, resolveSecretNames, ensurePassword, verifyAvailable,
            canWrite, afterSave);

    internal async Task SaveAsync(CatalogItem item, CancellationToken cancellationToken,
        Action<CatalogDocument, DocumentProperties>? recordChanges = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        verifyAvailable?.Invoke();
        if (!IsCurrent())
        {
            throw new CatalogSaveSourceChangedException();
        }

        var changes = ComputeChanges(item.Properties);
        if (changes.Count == 0)
        {
            return;
        }

        var secretNames = resolveSecretNames?.Invoke();
        foreach (var key in changes.Keys)
        {
            CatalogItemPropertyStore.ValidateTextProperty(key, secretNames);
        }

        if (ensurePassword is not null && secretNames is not null &&
            changes.Any(change => change.Value.Value is not null &&
                CatalogPropertyProtection.HasPlaintextSecretField(change.Key, change.Value.Value, secretNames)) &&
            !await ensurePassword())
        {
            return;
        }

        cancellationToken.ThrowIfCancellationRequested();
        verifyAvailable?.Invoke();
        if (!IsCurrent())
        {
            throw new CatalogSaveSourceChangedException();
        }

        var applied = new List<KeyValuePair<string, CapturedValue?>>();
        CatalogDocument? previous = null;
        CatalogDocument? updated = null;
        var database = repository.Collection.Database;
        CatalogTransactions.Run(database, () =>
        {
            verifyAvailable?.Invoke();
            if (!IsCurrent())
            {
                throw new CatalogSaveSourceChangedException();
            }

            if (canWrite is not null && !canWrite(repository))
            {
                return;
            }

            DatabaseGate.InBatch(database, () =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                var document = repository.Get(item.Id) ?? throw new CatalogSaveSourceChangedException();
                var properties = new DocumentProperties(document.Properties);
                var entryChanged = false;
                foreach (var (key, change) in changes)
                {
                    var storedValue = properties.GetValueOrDefault(key);
                    if (IsLocked(key, storedValue))
                    {
                        continue;
                    }

                    if (change.Value is null)
                    {
                        if (!properties.Remove(key))
                        {
                            continue;
                        }

                        applied.Add(new(key, null));
                        entryChanged = true;
                        continue;
                    }

                    properties[key] = PrepareValue(change.Value);
                    applied.Add(new(key, change.Snapshot));
                    entryChanged = true;
                }

                if (!entryChanged)
                {
                    return;
                }

                previous = document;
                updated = document.WithProperties(properties);
                repository.Save(document.Id, updated);
            });
        });

        if (applied.Count == 0)
        {
            return;
        }

        if (CatalogTransactions.IsActiveFor(database))
        {
            var previousBaseline = new Dictionary<string, CapturedValue>(baseline);
            CatalogTransactions.OnRollback(database, () =>
            {
                baseline.Clear();
                foreach (var (key, value) in previousBaseline) baseline[key] = value;
            });
        }

        foreach (var (key, snapshot) in applied)
        {
            if (snapshot is { } captured)
            {
                baseline[key] = captured;
            }
            else
            {
                baseline.Remove(key);
            }
        }

        if (recordChanges is not null && previous is not null && updated is not null)
        {
            CatalogTransactions.AfterCommit(database, () => recordChanges(updated, previous.Properties));
        }
        else
        {
            if (afterSave is not null)
                CatalogTransactions.AfterCommit(database, () => afterSave(repository, generation));
        }
    }

    private Dictionary<string, Change> ComputeChanges(ItemProperties properties) =>
        ComputeChanges(properties, baseline);

    internal static bool HasChanges(ItemProperties properties, Dictionary<string, CapturedValue> baseline) =>
        ComputeChanges(properties, baseline).Count > 0;

    private static Dictionary<string, Change> ComputeChanges(ItemProperties properties,
        Dictionary<string, CapturedValue> baseline)
    {
        var changes = new Dictionary<string, Change>(StringComparer.Ordinal);
        var keys = new HashSet<string>(baseline.Keys, StringComparer.Ordinal);
        foreach (var key in properties.Keys)
        {
            keys.Add(key);
        }

        foreach (var key in keys)
        {
            var hasCurrent = properties.TryGetValue(key, out var current);
            if (baseline.TryGetValue(key, out var captured))
            {
                if (!hasCurrent)
                {
                    changes[key] = new Change(null, null);
                    continue;
                }

                var currentCaptured = CaptureValue(key, current);
                if (!CapturedEquals(captured, currentCaptured))
                {
                    changes[key] = new Change(current, currentCaptured);
                }

                continue;
            }

            if (hasCurrent && current is not null)
            {
                changes[key] = new Change(current, CaptureValue(key, current));
            }
        }

        return changes;
    }

    private static object? PrepareValue(object? value)
    {
        if (CatalogPropertyModelRegistry.IsRegisteredModelValue(value))
        {
            return value;
        }

        if (value is JsonElement element)
        {
            if (!NativeJsonPropertyValue.TryRead(element, out var native))
            {
                throw new UnsupportedCatalogQueryException("a property value that cannot be stored as JSON");
            }

            return native;
        }

        var json = JsonSerializer.SerializeToElement(value, value?.GetType() ?? typeof(object),
            JsonSerializerOptions.Web);
        if (!NativeJsonPropertyValue.TryRead(json, out var stored))
        {
            throw new UnsupportedCatalogQueryException("a property value that cannot be stored as JSON");
        }

        return stored;
    }

    private bool IsCurrent() =>
        catalog.Generation == generation && ReferenceEquals(catalog.Repository, repository);

    private static bool IsLocked(string key, object? value) =>
        CatalogPropertyProtection.IsEncrypted(value) ||
        CatalogPropertyProtection.ContainsEncryptedField(key, value) &&
        !CatalogPropertyProtection.CanUnlock([new(key, value)], CatalogPropertyProtection.CatalogPassword);

    internal static Dictionary<string, CapturedValue> Capture(ItemProperties properties)
    {
        var result = new Dictionary<string, CapturedValue>(properties.Count, StringComparer.Ordinal);
        foreach (var (key, value) in properties)
        {
            result[key] = CaptureValue(key, value);
        }

        return result;
    }

    private static CapturedValue CaptureValue(string key, object? value)
    {
        if (value is Blob)
        {
            return new CapturedValue(false, CopyFallback(value));
        }

        return TryNormalizeValue(key, value, out var normalized)
            ? new CapturedValue(true, normalized)
            : new CapturedValue(false, CopyFallback(value));
    }

    private static bool TryNormalizeValue(string key, object? value, out object? normalized)
    {
        try
        {
            object? candidate = value;
            if (value is not null &&
                CatalogPropertyModelRegistry.TrySerializeModel(key, value, false, null, out var serialized) &&
                !ReferenceEquals(serialized, value))
            {
                candidate = serialized;
            }

            var element = candidate switch
            {
                null => JsonSerializer.SerializeToElement<object?>(null, JsonSerializerOptions.Web),
                JsonElement json => json,
                _ => JsonSerializer.SerializeToElement(candidate, candidate.GetType(), JsonSerializerOptions.Web)
            };
            return NativeJsonPropertyValue.TryRead(element, out normalized);
        }
        catch (Exception)
        {
            normalized = null;
            return false;
        }
    }

    private static object? CopyFallback(object? value)
    {
        try
        {
            return CatalogItemProjection.CopyPropertyValue(value);
        }
        catch (Exception)
        {
            return value;
        }
    }

    private static bool CapturedEquals(CapturedValue left, CapturedValue right) =>
        left.IsComparable == right.IsComparable &&
        (left.IsComparable ? AreEqual(left.Value, right.Value) : ReferenceEquals(left.Value, right.Value) ||
            AreEqual(left.Value, right.Value));

    private static bool AreEqual(object? left, object? right)
    {
        if (ReferenceEquals(left, right))
        {
            return true;
        }

        if (left is null || right is null)
        {
            return false;
        }

        if (left is string leftText && right is string rightText)
        {
            return string.Equals(leftText, rightText, StringComparison.Ordinal);
        }

        if (left is byte[] leftBytes && right is byte[] rightBytes)
        {
            return leftBytes.AsSpan().SequenceEqual(rightBytes);
        }

        if (left is Blob leftBlob && right is Blob rightBlob)
        {
            return string.Equals(leftBlob.ContentType, rightBlob.ContentType, StringComparison.Ordinal) &&
                (leftBlob.Content ?? []).AsSpan().SequenceEqual(rightBlob.Content ?? []);
        }

        if (left is IDictionary<string, object?> leftMap && right is IDictionary<string, object?> rightMap)
        {
            return leftMap.Count == rightMap.Count && leftMap.All(pair =>
                rightMap.TryGetValue(pair.Key, out var other) && AreEqual(pair.Value, other));
        }

        if (left is IList leftList && right is IList rightList)
        {
            return leftList.Count == rightList.Count &&
                Enumerable.Range(0, leftList.Count).All(index => AreEqual(leftList[index], rightList[index]));
        }

        return Equals(left, right);
    }

    internal readonly record struct CapturedValue(bool IsComparable, object? Value);

    private readonly record struct Change(object? Value, CapturedValue? Snapshot);
}
