using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Core.Catalog.Exceptions;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.SDK.Capabilities.FileFormats;
using SkyCD.SDK.Models;

namespace SkyCD.Core.Catalog;

internal sealed record CatalogFileImport(
    IReadOnlyList<CatalogItem> Records, IReadOnlyDictionary<string, JsonElement> Sections)
{
    internal static async Task<CatalogFileImport> ReadAsync(
        FileReadResult input,
        CancellationToken cancellationToken)
    {
        var records = new List<CatalogItem>();
        await foreach (var record in input.Records.WithCancellation(cancellationToken).ConfigureAwait(false))
        {
            cancellationToken.ThrowIfCancellationRequested();
            records.Add(record);
        }

        var sections = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var (name, value) in input.Metadata)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(name) || value is JsonElement { ValueKind: JsonValueKind.Undefined })
            {
                throw new InvalidCatalogPayloadException();
            }

            sections.Add(name, value is JsonElement element
                ? element.Clone()
                : JsonSerializer.SerializeToElement(value, JsonSerializerOptions.Web));
        }

        cancellationToken.ThrowIfCancellationRequested();
        return new CatalogFileImport(records, sections);
    }
}
