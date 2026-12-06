using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Avalonia.Data;
using SkyCD.SDK.Localization;
using SkyCD.UI.Localization;
using Xunit;

namespace SkyCD.App.Tests;

public class LocalizationTests : IDisposable
{
    private readonly CultureInfo originalCulture = CultureInfo.CurrentCulture;
    private readonly CultureInfo originalUiCulture = CultureInfo.CurrentUICulture;
    private readonly CultureInfo? originalDefaultCulture = CultureInfo.DefaultThreadCurrentCulture;
    private readonly CultureInfo? originalDefaultUiCulture = CultureInfo.DefaultThreadCurrentUICulture;

    public void Dispose()
    {
        CultureInfo.CurrentCulture = originalCulture;
        CultureInfo.CurrentUICulture = originalUiCulture;
        CultureInfo.DefaultThreadCurrentCulture = originalDefaultCulture;
        CultureInfo.DefaultThreadCurrentUICulture = originalDefaultUiCulture;
    }

    [Fact]
    public void Constructor_LoadsEmbeddedCoreCatalog()
    {
        var service = new LocalizationService();

        Assert.Equal("Cancel", service.Get(UiKeys.Cancel, CultureInfo.GetCultureInfo("en")));
    }

    [Fact]
    public void TranslateExtension_BindsToSharedServiceIndexer()
    {
        var extension = new TranslateExtension(UiKeys.Cancel);

        var binding = Assert.IsType<Binding>(extension.ProvideValue(null!));

        Assert.Same(LocalizationService.Current, binding.Source);
        Assert.Equal($"[{UiKeys.Cancel}]", binding.Path);
        Assert.Equal(BindingMode.OneWay, binding.Mode);
    }

    [Fact]
    public void Get_FallsBackFromRegionToParentThenEnglish()
    {
        var service = new LocalizationService();
        service.Register("sample", new TranslationProvider(new Dictionary<string, string>
        {
            ["en"] = "greeting: Hello\nenglishOnly: English fallback",
            ["fr"] = "greeting: Bonjour",
            ["fr-CA"] = "regional: Allô"
        }));

        Assert.Equal("Allô", service.Get("sample.regional", CultureInfo.GetCultureInfo("fr-CA")));
        Assert.Equal("Bonjour", service.Get("sample.greeting", CultureInfo.GetCultureInfo("fr-CA")));
        Assert.Equal("English fallback", service.Get("sample.englishOnly", CultureInfo.GetCultureInfo("fr-CA")));
        Assert.Equal("Hello", service.Get("sample.greeting", CultureInfo.GetCultureInfo("ja-JP")));
        Assert.Equal("sample.missing", service.Get("sample.missing"));
    }

    [Fact]
    public void SetCulture_UpdatesLookupAndNotifiesBindings()
    {
        var service = new LocalizationService();
        service.Register("sample", new TranslationProvider(new Dictionary<string, string>
        {
            ["en"] = "greeting: Hello",
            ["fr"] = "greeting: Bonjour"
        }));
        var properties = new List<string?>();
        service.PropertyChanged += (_, args) => properties.Add(args.PropertyName);

        service.SetCulture(CultureInfo.GetCultureInfo("fr"));

        Assert.Equal("fr", service.CurrentCulture.Name);
        Assert.Equal("Bonjour", service.Get("sample.greeting"));
        Assert.Contains(nameof(LocalizationService.CurrentCulture), properties);
        Assert.Contains("Item[]", properties);
    }

    [Fact]
    public void Register_AfterCultureSelectionMakesTranslationsAvailableImmediately()
    {
        var service = new LocalizationService();
        service.SetCulture(CultureInfo.GetCultureInfo("fr-CA"));
        Assert.Equal("sample.title", service.Get("sample.title"));

        service.Register("sample", new TranslationProvider(new Dictionary<string, string>
        {
            ["en"] = "title: Title",
            ["fr"] = "title: Titre"
        }));

        Assert.Equal("Titre", service.Get("sample.title"));
    }

    [Fact]
    public void ReplaceAndUnregister_OnlyAffectTheRegisteredNamespace()
    {
        var service = new LocalizationService();
        service.Register("first", new TranslationProvider(new Dictionary<string, string> { ["en"] = "title: First\nold: Old" }));
        service.Register("second", new TranslationProvider(new Dictionary<string, string> { ["en"] = "title: Second" }));
        service.Register("first", new TranslationProvider(new Dictionary<string, string> { ["en"] = "title: Replacement" }));

        Assert.Equal("Replacement", service.Get("first.title", CultureInfo.GetCultureInfo("en")));
        Assert.Equal("first.old", service.Get("first.old"));
        Assert.Equal("Second", service.Get("second.title", CultureInfo.GetCultureInfo("en")));

        service.Unregister("first");

        Assert.Equal("first.title", service.Get("first.title"));
        Assert.Equal("Second", service.Get("second.title", CultureInfo.GetCultureInfo("en")));
    }

    [Fact]
    public void NestedYaml_ResolvesSurfaceScreenKeys()
    {
        var service = new LocalizationService();
        service.SetCulture(CultureInfo.GetCultureInfo("en"));
        service.Register("sample", new TranslationProvider(new Dictionary<string, string>
        {
            ["en"] = """
                common:
                  save: Save
                dialog:
                  location:
                    latitude: Latitude
                """
        }));

        Assert.Equal("Save", service.Get("sample.common.save"));
        Assert.Equal("Latitude", service.Get("sample.dialog.location.latitude"));
    }

    [Fact]
    public void Format_UsesSmartFormatPluralRules()
    {
        var service = new LocalizationService();
        service.SetCulture(CultureInfo.GetCultureInfo("en"));
        service.Register("sample", new TranslationProvider(new Dictionary<string, string>
        {
            ["en"] = "count: '{0} {0:plural:item|items}'"
        }));

        Assert.Equal("1 item", service.Format("sample.count", 1));
        Assert.Equal("2 items", service.Format("sample.count", 2));
    }

    [Fact]
    public void Format_UsesSelectedCultureForNumbers()
    {
        var service = new LocalizationService();
        var culture = CultureInfo.GetCultureInfo("lt-LT");
        service.SetCulture(culture);
        service.Register("sample", new TranslationProvider(new Dictionary<string, string>
        {
            ["en"] = "amount: '{0:N2}'"
        }));
        const decimal amount = 1234.5m;

        var formatted = service.Format("sample.amount", amount);

        Assert.Equal(amount.ToString("N2", culture), formatted);
        Assert.Contains(",50", formatted, StringComparison.Ordinal);
    }

    [Fact]
    public void Register_BrokenRefreshKeepsLastGoodCatalogPerLanguage()
    {
        var service = new LocalizationService();
        service.Register("sample", new TranslationProvider(new Dictionary<string, string>
        {
            ["en"] = "title: Original",
            ["lt"] = "title: Originalus"
        }));

        Assert.Equal("Originalus", service.Get("sample.title", CultureInfo.GetCultureInfo("lt")));

        // A refresh with unparsable YAML must not throw: the valid culture moves to the
        // new catalog while the broken one keeps serving its last good value.
        service.Register("sample", new TranslationProvider(new Dictionary<string, string>
        {
            ["en"] = "title: Replacement",
            ["lt"] = "title: First\ntitle: Duplicate"
        }));

        Assert.Equal("Replacement", service.Get("sample.title", CultureInfo.GetCultureInfo("en")));
        Assert.Equal("Originalus", service.Get("sample.title", CultureInfo.GetCultureInfo("lt")));
        Assert.Equal("sample.missing", service.Get("sample.missing"));
    }

    [Fact]
    public void Register_LoadsCatalogsOnDemand()
    {
        var service = new LocalizationService();
        var provider = new CountingProvider(new Dictionary<string, string>
        {
            ["en"] = "title: Title",
            ["lt"] = "title: Pavadinimas"
        });
        service.Register("sample", provider);

        Assert.Equal(0, provider.SnapshotReads);
        Assert.Empty(provider.CatalogReads);

        Assert.Equal("Title", service.Get("sample.title", CultureInfo.GetCultureInfo("en")));
        Assert.Equal(0, provider.SnapshotReads);
        Assert.Equal(["en"], provider.CatalogReads.Keys);

        Assert.Equal("Title", service.Get("sample.title", CultureInfo.GetCultureInfo("en")));
        Assert.Equal(["en"], provider.CatalogReads.Keys);

        Assert.Equal("Pavadinimas", service.Get("sample.title", CultureInfo.GetCultureInfo("lt")));
        Assert.Equal(0, provider.SnapshotReads);
        Assert.Equal(2, provider.CatalogReads.Count);
    }

    [Fact]
    public void Get_ThrowingProviderFallsBackWithoutThrowing()
    {
        var service = new LocalizationService();
        service.Register("sample", new ThrowingProvider());

        Assert.Equal("sample.title", service.Get("sample.title", CultureInfo.GetCultureInfo("en")));
        Assert.Equal("sample.title", service.Get("sample.title", CultureInfo.GetCultureInfo("en")));
    }

    [Fact]
    public void Get_NullYamlValueFallsBackToEnglish()
    {
        var service = new LocalizationService();
        service.Register("sample", new TranslationProvider(new Dictionary<string, string>
        {
            ["en"] = "title: English title",
            ["lt"] = "title: null"
        }));

        Assert.Equal("English title", service.Get("sample.title", CultureInfo.GetCultureInfo("lt")));
    }

    [Fact]
    public void ForNamespace_ResolvesShortKeysWithoutPrefixes()
    {
        var service = new LocalizationService();
        service.Register("sample", new TranslationProvider(new Dictionary<string, string>
        {
            ["en"] = "title: Title\ncount: '{0} {0:plural:item|items}'",
            ["lt"] = "title: Pavadinimas"
        }));
        var text = service.ForNamespace("sample");

        Assert.Equal("Title", text.Get("title", CultureInfo.GetCultureInfo("en")));
        Assert.Equal("Pavadinimas", text.Get("title", CultureInfo.GetCultureInfo("lt")));
        Assert.Equal("missing", text.Get("missing"));
        Assert.Equal("1 item", text.Format("count", 1));
        Assert.Equal("absent", text.Format("absent", 1));
    }

    [Fact]
    public void ForNamespace_FormatFallsBackDownTheChain()
    {
        var service = new LocalizationService();
        service.Register("sample", new TranslationProvider(new Dictionary<string, string>
        {
            ["en"] = "title: Title",
            ["fr"] = "title: Titre"
        }));
        var text = service.ForNamespace("sample");
        service.SetCulture(CultureInfo.GetCultureInfo("fr-CA"));

        Assert.Equal("Titre", text.Format("title"));
        Assert.Equal("missing", text.Format("missing"));
    }

    [Fact]
    public void ForPlugin_MapsPluginIdToNamespaceWithLegacyFallback()
    {
        var service = new LocalizationService();
        service.Register("plugins.feature.demo", new TranslationProvider(new Dictionary<string, string>
        {
            ["en"] = "title: Demo"
        }));
        service.RegisterPluginNamespace("demo", "plugins.feature.demo");

        Assert.Equal("Demo", service.ForPlugin("demo").Get("title", CultureInfo.GetCultureInfo("en")));

        service.Register("plugins.unknown", new TranslationProvider(new Dictionary<string, string>
        {
            ["en"] = "title: Legacy"
        }));

        Assert.Equal("Legacy", service.ForPlugin("unknown").Get("title", CultureInfo.GetCultureInfo("en")));

        service.Unregister("plugins.feature.demo");

        Assert.Equal("title", service.ForPlugin("demo").Get("title"));
    }

    [Fact]
    public void TranslateExtension_NamespaceBindsQualifiedKey()
    {
        var extension = new TranslateExtension("Cancel") { Namespace = "core.ui" };

        var binding = Assert.IsType<Binding>(extension.ProvideValue(null!));

        Assert.Same(LocalizationService.Current, binding.Source);
        Assert.Equal("[core.ui.Cancel]", binding.Path);
    }

    [Fact]
    public void CreateBinding_NamespaceOverloadBindsQualifiedKey()
    {
        var binding = TranslateExtension.CreateBinding("core.ui", "Cancel");

        Assert.Same(LocalizationService.Current, binding.Source);
        Assert.Equal("[core.ui.Cancel]", binding.Path);
    }

    private sealed class TranslationProvider(IReadOnlyDictionary<string, string> translations) : ITranslationProvider
    {
        public IReadOnlyDictionary<string, string> GetTranslations() => translations;
    }

    private sealed class CountingProvider(IReadOnlyDictionary<string, string> catalogs) : ITranslationProvider
    {
        public int SnapshotReads { get; private set; }
        public Dictionary<string, int> CatalogReads { get; } = new(StringComparer.OrdinalIgnoreCase);

        public IReadOnlyDictionary<string, string> GetTranslations()
        {
            SnapshotReads++;
            throw new InvalidOperationException("Catalogs must load on demand, not as an eager snapshot.");
        }

        public string? GetCatalog(string cultureName)
        {
            CatalogReads[cultureName] = CatalogReads.GetValueOrDefault(cultureName) + 1;
            return catalogs.GetValueOrDefault(cultureName);
        }

        public IReadOnlySet<string> GetSupportedCultures() =>
            catalogs.Keys.ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    private sealed class ThrowingProvider : ITranslationProvider
    {
        public IReadOnlyDictionary<string, string> GetTranslations() => throw new InvalidOperationException("Broken provider.");
    }
}
