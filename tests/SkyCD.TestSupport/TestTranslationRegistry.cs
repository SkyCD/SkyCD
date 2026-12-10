using System;
using System.Collections.Generic;
using SkyCD.SDK.Localization;

namespace SkyCD.TestSupport;

public sealed class TestTranslationRegistry : ITranslationRegistry
{
    private readonly List<EmbeddedTranslationCatalog> catalogs = [];

    public IReadOnlyList<EmbeddedTranslationCatalog> Catalogs => catalogs;

    public void RegisterCatalog(EmbeddedTranslationCatalog catalog) => catalogs.Add(catalog);

    public static IReadOnlyList<EmbeddedTranslationCatalog> Collect(Action<ITranslationRegistry> construct)
    {
        var registry = new TestTranslationRegistry();
        construct(registry);
        return registry.Catalogs;
    }
}
