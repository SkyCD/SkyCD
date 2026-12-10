using System;

namespace SkyCD.Plugin.Host.Menu;

/// <summary>Resolves optional user-facing text for a plugin menu exception.</summary>
public delegate string? PluginMenuExceptionTranslator(string? pluginId, Exception exception);
