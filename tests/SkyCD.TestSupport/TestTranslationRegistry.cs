using System;
using System.Collections.Generic;
using SkyCD.SDK.Localization;

namespace SkyCD.TestSupport;

public sealed class TestTranslationRegistry(ITranslationProvider? translations = null) : ITranslationRegistry
{
    private readonly List<EmbeddedTranslationCatalog> catalogs = [];

    public IReadOnlyList<EmbeddedTranslationCatalog> Catalogs => catalogs;

    public string Get(string key) => translations?.Get(key) ?? key;

    public string Format(string key, params object[] arguments) => translations?.Format(key, arguments) ?? key;

    public void RegisterCatalog(EmbeddedTranslationCatalog catalog) => catalogs.Add(catalog);

    public static IReadOnlyList<EmbeddedTranslationCatalog> Collect(Action<ITranslationRegistry> construct)
    {
        var registry = new TestTranslationRegistry();
        construct(registry);
        return registry.Catalogs;
    }
}
