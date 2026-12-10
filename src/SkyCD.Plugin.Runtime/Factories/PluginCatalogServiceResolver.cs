using SkyCD.SDK.Services;

namespace SkyCD.Plugin.Runtime.Factories;

/// <summary>Resolves the catalog service bound to a single plugin identity.</summary>
public delegate ICatalogService PluginCatalogServiceResolver(string pluginId);
