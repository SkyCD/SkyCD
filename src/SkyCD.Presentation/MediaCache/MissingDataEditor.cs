using System;
using System.Collections.Generic;
using System.Linq;
using SkyCD.Documents;
using SkyCD.Documents.Repository;

namespace SkyCD.Presentation.MediaCache;

public sealed class MissingDataEditor(CatalogDocumentRepository repository, IMediaCacheStore store)
{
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

        var mimeType = FileMimeTypeResolver.Resolve(entry);
        string[] fields = mimeType?.Split('/')[0].ToLowerInvariant() switch
        {
            "video" => ["Title", "Genre", "Description"],
            "audio" => ["Title", "Artist", "Album", "Genre", "Description"],
            "image" => ["Title", "Description"],
            _ when mimeType is "application/pdf" or "application/epub+zip" =>
                ["Title", "Author", "Description"],
            _ => ["Description"]
        };
        return fields.Where(field => !populated.Contains(field)).ToArray();
    }

    public void Save(string entryId, IReadOnlyDictionary<string, string?> values)
    {
        var entry = repository.Get(entryId);
        if (entry is null)
        {
            return;
        }

        var edits = GetMissingFields(entryId)
            .Where(key => values.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value))
            .ToArray();
        if (edits.Length == 0)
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
