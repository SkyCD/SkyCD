using System;
using System.Collections.Generic;
using System.Linq;

namespace SkyCD.Plugin.CatalogExport;

/// <summary>
/// Prepares payload rows for the <c>skycd.catalog.v1</c> table exporters. Rows are
/// normalized to <see cref="CatalogExportRow"/> and, unless the caller asks to keep the
/// incoming sequence, ordered by node id so every format writes them the same way.
/// </summary>
internal static class CatalogExportRows
{
    internal static IReadOnlyList<CatalogExportRow> Prepare(
        IEnumerable<IReadOnlyDictionary<string, object?>> rows,
        bool preserveInputOrder)
    {
        var prepared = rows.Select(CatalogExportRow.FromRow);
        return preserveInputOrder
            ? prepared.ToList()
            : prepared.OrderBy(static row => row.NodeId, StringComparer.Ordinal).ToList();
    }
}
