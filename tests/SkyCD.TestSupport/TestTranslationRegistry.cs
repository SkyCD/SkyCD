using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Capabilities.AutoTranslation;
using SkyCD.SDK.Localization;
using SkyCD.SDK.Services;

namespace SkyCD.TestSupport;

public sealed class TestTranslationRegistry(
    Func<string, string>? get = null, Func<string, object[], string>? format = null) : ITranslationService
{
    private readonly List<EmbeddedTranslationCatalog> catalogs = [];

    public IReadOnlyList<EmbeddedTranslationCatalog> Catalogs => catalogs;
    public IReadOnlyList<ConfiguredAutomaticTranslator> ConfiguredAutomaticTranslators => [];

    public string Get(string key) => get?.Invoke(key) ?? key;

    public string Format(string key, params object[] arguments) => format?.Invoke(key, arguments) ?? key;

    public void RegisterCatalog(EmbeddedTranslationCatalog catalog) => catalogs.Add(catalog);

    public Task<string> DoAutomaticTranslatationAsync(string serviceId, string text, string? langFrom, string langTo,
        CancellationToken cancellationToken = default) => throw new NotSupportedException();

    public static IReadOnlyList<EmbeddedTranslationCatalog> Collect(Action<ITranslationService> construct)
    {
        var registry = new TestTranslationRegistry();
        construct(registry);
        return registry.Catalogs;
    }
}
