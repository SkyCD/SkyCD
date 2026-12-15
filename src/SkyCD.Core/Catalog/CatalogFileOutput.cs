using System.Collections.Generic;
using SkyCD.SDK.Capabilities.Catalog;

namespace SkyCD.Core.Catalog;

internal sealed record CatalogFileOutput(
    IEnumerable<CatalogRecord> Records, IReadOnlyDictionary<string, object?>? Metadata);
