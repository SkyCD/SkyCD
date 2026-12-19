using System.Collections.Generic;
using SkyCD.SDK.Capabilities.Catalog;
using SdkProperties = SkyCD.SDK.Properties.PropertiesCollection;

namespace SkyCD.Core.Catalog;

internal sealed record CatalogFileOutput(
    IEnumerable<CatalogRecord> Records, SdkProperties Properties);
