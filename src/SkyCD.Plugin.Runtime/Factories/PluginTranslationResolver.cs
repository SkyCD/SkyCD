using System;

namespace SkyCD.Plugin.Runtime.Factories;

/// <summary>Resolves catalog lookup delegates for a plugin translation namespace.</summary>
public delegate (Func<string, string> Get, Func<string, object[], string> Format)? PluginTranslationResolver(
    string namespaceName);
