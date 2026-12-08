using SkyCD.SDK.Capabilities.Configuration;

namespace SkyCD.Plugin.Runtime.Configuration;

public sealed class PluginSettingsStore(PluginConfigurationStore store, string pluginId) : IPluginSettingsStore
{
    public bool TryGetValue(string key, out string? value) => store.GetSettings(pluginId).TryGetValue(key, out value);

    public void SetValue(string key, string? value) => store.SetValue(pluginId, key, value);
}
