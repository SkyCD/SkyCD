using System;
using System.Collections.Generic;
using System.Linq;
using SkyCD.Documents;
using SkyCD.Documents.Repository;

namespace SkyCD.Presentation.MediaCache;

public sealed class MissingDataEditor(CatalogDocumentRepository repository, IMediaCacheStore store,
    RequiredFieldRules? fieldRules = null)
{
    private readonly RequiredFieldRules requiredFields = fieldRules ?? new();

    public MissingDataEditor WithRules(RequiredFieldRules rules) => new(repository, store, rules);

    public IReadOnlyList<string> GetMissingFields(string entryId)
    {
        var entry = repository.Get(entryId);
        if (entry is null)
        {
            return [];
        }

        var records = store.GetRecordsForEntry(entryId);
        var populated = records
            .Where(record => record.State is MediaCacheRecordState.Captured or MediaCacheRecordState.Stale
                or MediaCacheRecordState.Missing)
            .SelectMany(record => record.Metadata)
            .Where(value => HasValue(value.GetPayload()))
            .Select(value => value.Key)
            .Concat(entry.Properties.Where(pair => HasValue(pair.Value)).Select(pair => pair.Key))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (populated.Contains(CatalogDescriptionService.DescriptionFieldKey))
        {
            populated.Add("Description");
        }

        var type = requiredFields.ResolveFileType(entry);
        FileMimeTypeResolver.SaveResolvedType(repository, entry, type);
        return requiredFields.ForMimeType(type).Where(field => !populated.Contains(field)).ToArray();
    }

    public void Save(string entryId, IReadOnlyDictionary<string, string?> values)
    {
        var edits = GetMissingFields(entryId)
            .Where(key => values.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value))
            .ToArray();
        if (edits.Length == 0 || repository.Get(entryId) is not { } entry)
        {
            return;
        }

        var updated = entry.WithName(entry.Name);
        foreach (var key in edits)
        {
            updated.Properties[key] = values[key]!.Trim();
        }
        repository.Save(updated.Id, updated);
    }

    private static bool HasValue(object? value) =>
        value is not null && (value is not string text || !string.IsNullOrWhiteSpace(text));
}
