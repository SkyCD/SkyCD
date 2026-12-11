using SkyCD.SDK.Localization;

namespace SkyCD.Plugin.Runtime.Factories;

/// <summary>Resolves the host lookup service for a plugin translation namespace.</summary>
public delegate ITranslationProvider? PluginTranslationResolver(string namespaceName);
