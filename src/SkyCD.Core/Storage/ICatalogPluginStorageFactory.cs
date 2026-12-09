using SkyCD.SDK.Capabilities.Storage;

namespace SkyCD.Core.Storage;

public interface ICatalogPluginStorageFactory
{
    IPluginDataStorage ForPlugin(string pluginId);
}
