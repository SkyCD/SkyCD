using SkyCD.SDK.Collections;

namespace SkyCD.Plugin.Runtime.Factories;

/// <summary>Resolves the catalog collection bound to a single plugin identity.</summary>
public delegate ICatalogCollection PluginCatalogCollectionResolver(string pluginId);
