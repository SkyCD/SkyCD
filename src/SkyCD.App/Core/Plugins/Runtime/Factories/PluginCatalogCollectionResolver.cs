using SkyCD.SDK.Database.Catalog;

namespace SkyCD.Plugin.Runtime.Factories;

/// <summary>Resolves the catalog collection bound to a single plugin identity.</summary>
public delegate ICatalogCollection PluginCatalogCollectionResolver(string pluginId);
