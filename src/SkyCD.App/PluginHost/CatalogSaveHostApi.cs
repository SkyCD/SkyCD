using System;
using SkyCD.Core.Plugins.Runtime.FileFormats;
using SkyCD.Database.CouchbaseLite;
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.Presentation.Catalog;

namespace SkyCD.App.PluginHost;

/// <summary>Routes writes for independently addressable working catalogs through the loaded formats.</summary>
public sealed partial class CatalogSaveHostApi(
    RepositoryManager repositories,
    OpenCatalogState openCatalog,
    Func<PluginManager> pluginManager,
    Func<FileFormatManager> formats);
