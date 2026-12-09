using SkyCD.SDK.Capabilities.Storage;
using SkyCD.SDK.Services;

namespace SkyCD.Core.Storage;

public interface ICatalogPluginStorageFactory
{
    IPluginDocumentService ForPlugin(string pluginId);
}
