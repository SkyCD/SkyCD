using SkyCD.SDK.Capabilities.Configuration;

namespace SkyCD.Plugin.Runtime.Configuration;

/// <summary>Registration of one configuration page contributed by a plugin.</summary>
public sealed record PluginConfigurationRegistration(string PluginId, string PluginName, string ConfigurationId,
    IPluginConfigurationPage Page, int DescriptorIndex = 0);
