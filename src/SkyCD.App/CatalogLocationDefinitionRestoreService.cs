using System;
using System.Collections.Generic;
using System.Text;
using System.Text.Json;
using SkyCD.Couchbase.Repository;
using SkyCD.Documents;
using SkyCD.UI.Configuration;

namespace SkyCD.App;

internal static class CatalogLocationDefinitionRestoreService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public static IReadOnlyList<LocationDocument>? Extract(object? payload)
    {
        if (payload is not JsonElement { ValueKind: JsonValueKind.Object } json ||
            !json.TryGetProperty(CatalogScopeDataService.LocationDefinitionsName, out var definitions))
        {
            return null;
        }

        List<LocationDocument?>? locations;
        try
        {
            locations = definitions.Deserialize<List<LocationDocument?>>(JsonOptions);
        }
        catch (JsonException)
        {
            throw new InvalidCatalogPayloadException();
        }

        if (locations is null)
        {
            throw new InvalidCatalogPayloadException();
        }

        var ids = new HashSet<string>(StringComparer.Ordinal);
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<LocationDocument>(locations.Count);
        foreach (var location in locations)
        {
            if (location is null || string.IsNullOrWhiteSpace(location.Id) ||
                Encoding.UTF8.GetByteCount(location.Id) > 240 || string.IsNullOrWhiteSpace(location.Name) ||
                !ids.Add(location.Id) || !names.Add(location.Name.Trim()) ||
                ((location.Latitude.HasValue || location.Longitude.HasValue) &&
                    !LocationGeography.HasValidCoordinates(location.Latitude, location.Longitude)))
            {
                throw new InvalidCatalogPayloadException();
            }

            location.Name = location.Name.Trim();
            result.Add(location);
        }

        return result;
    }

    public static void Replace(IRepository<LocationDocument> repository, IReadOnlyList<LocationDocument> definitions)
    {
        var retainedIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var location in definitions)
        {
            retainedIds.Add(location.Id);
            repository.Save(location.Id, location);
        }

        foreach (var existing in repository.GetAll())
        {
            if (!retainedIds.Contains(existing.Id))
            {
                using var document = repository.Collection.GetDocument(existing.Id);
                if (document is not null)
                {
                    repository.Collection.Delete(document);
                }
            }
        }
    }
}
