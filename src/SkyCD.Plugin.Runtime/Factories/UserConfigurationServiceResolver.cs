using SkyCD.SDK.Services;

namespace SkyCD.Plugin.Runtime.Factories;

/// <summary>Resolves the configuration navigation service for a single plugin identity.</summary>
public delegate IUserConfigurationService UserConfigurationServiceResolver(string pluginId);
