using System.Collections.Generic;

using SdkProperties = SkyCD.SDK.Database.Catalog.Properties.PropertiesCollection;
using SkyCD.SDK.Database.Catalog.Items;

namespace SkyCD.Core.Catalog.FileFormats;

internal sealed record CatalogFileOutput(
    IEnumerable<CatalogItem> Records, SdkProperties Properties);
