using System.Collections.Generic;
using SkyCD.SDK.Capabilities.Catalog;
using SdkProperties = SkyCD.SDK.Properties.PropertiesCollection;
using SkyCD.SDK.Models;

namespace SkyCD.Core.Catalog;

internal sealed record CatalogFileOutput(
    IEnumerable<CatalogItem> Records, SdkProperties Properties);
