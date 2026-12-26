using System;
using System.Collections.Generic;
using System.Text.Json;
using SkyCD.Core.Catalog.Exceptions;
using SkyCD.SDK.FileFormats.DataLoss;


namespace SkyCD.Core.Catalog.FileFormats;

internal static class CatalogPayloadMetadata
{
    private static readonly JsonSerializerOptions ScopeOptions = new() { PropertyNameCaseInsensitive = true };

    internal static FileFormatDataLossCollection GetUnrestoredScope(object? payload)
    {
        var scope = new FileFormatDataLossCollection();
        if (TryGetValue(payload, "catalogScope", out var summaries))
        {
            try
            {
                var items = summaries.Deserialize<LegacyCatalogScopeItem[]>(ScopeOptions) ?? [];
                foreach (var item in items)
                {
                    if (item.AffectedCount < 0) throw new InvalidCatalogPayloadException();
                    switch (item.Category)
                    {
                        case "statuses": scope.Add(FileFormatDataLossCategories.Statuses, item.AffectedCount); break;
                        case "catalogMetadata": scope.Add(FileFormatDataLossCategories.CatalogMetadata, item.AffectedCount); break;
                        case "entries": scope.Add(FileFormatDataLossCategories.Entries, item.AffectedCount); break;
                        case "collections": scope.Add("core.file_formats.data_loss.legacy_virtual_collections", item.AffectedCount); break;
                        case "loans": scope.Add("core.file_formats.data_loss.legacy_active_loans", item.AffectedCount); break;
                        case "borrowers": scope.Add("core.file_formats.data_loss.legacy_borrowers", item.AffectedCount); break;
                        case "scanExclusions": case "aiScanExclusions": break;
                        default: scope.Add(item.Name, item.AffectedCount); break;
                    }
                }
            }
            catch (JsonException)
            {
                throw new InvalidCatalogPayloadException();
            }
        }

        return scope;
    }

    private sealed record LegacyCatalogScopeItem(string Category, string Name, long AffectedCount);

    internal static bool TryGetValue(object? payload, string key, out JsonElement value)
    {
        if (payload is CatalogFileImport import)
        {
            return import.Sections.TryGetValue(key, out value);
        }

        if (payload is JsonElement { ValueKind: JsonValueKind.Object } json)
        {
            return json.TryGetProperty(key, out value);
        }

        if (payload is IReadOnlyDictionary<string, object?> fields &&
            fields.TryGetValue(key, out var field) && field is JsonElement element)
        {
            value = element;
            return true;
        }

        value = default;
        return false;
    }
}
