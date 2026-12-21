using SkyCD.SDK.UI;

namespace SkyCD.Plugin.Runtime.Factories;

/// <summary>Resolves the user interface service for a single plugin identity.</summary>
public delegate IUserInterfaceService UserInterfaceServiceResolver(string pluginId);
