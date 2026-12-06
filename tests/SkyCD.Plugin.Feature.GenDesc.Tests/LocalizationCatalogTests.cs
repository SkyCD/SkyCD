using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using SkyCD.Plugin.Feature.GenDesc.Localization;
using SkyCD.SDK.Localization;
using Xunit;
using YamlDotNet.Serialization;

namespace SkyCD.Plugin.Feature.GenDesc.Tests;

public sealed class LocalizationCatalogTests
{
    [Fact]
    public void SupportedCulturesAreEnglishAndLithuanian()
    {
        Assert.Equivalent(new[] { "en", "lt" }, RegisteredCatalog().GetSupportedCultures());
    }

    [Fact]
    public void CatalogServesOnlyTheRequestedLanguage()
    {
        var catalogs = RegisteredCatalog();

        Assert.Contains("Generate .nfo...", catalogs.GetCatalog("en"));
        Assert.DoesNotContain("Generuoti .nfo...", catalogs.GetCatalog("en"));
        Assert.Contains("Generuoti .nfo...", catalogs.GetCatalog("lt"));
    }

    [Fact]
    public void UnknownCultureReturnsNullSoTheHostFallsBackToEnglish()
    {
        Assert.Null(RegisteredCatalog().GetCatalog("fr"));
    }

    [Fact]
    public void BlankCultureIsRejected()
    {
        Assert.Throws<ArgumentException>(() => RegisteredCatalog().GetCatalog(" "));
    }

    [Fact]
    public void TranslationsMatchTheEmbeddedCatalogs()
    {
        var catalogs = RegisteredCatalog();
        var translations = new GenDescPlugin().GetTranslations();

        Assert.Equivalent(new[] { "en", "lt" }, translations.Keys);
        Assert.Equal(catalogs.GetCatalog("en"), translations["en"]);
        Assert.Equal(catalogs.GetCatalog("lt"), translations["lt"]);
    }

    [Fact]
    public void CatalogsParseToIdenticalFlatKeySets()
    {
        var catalogs = RegisteredCatalog();
        var english = Parse(catalogs.GetCatalog("en")!);
        var lithuanian = Parse(catalogs.GetCatalog("lt")!);

        Assert.Equivalent(english.Keys, lithuanian.Keys);
        Assert.All(english.Values, value => Assert.NotNull(value));
    }

    [Fact]
    public void EnglishCatalogCoversEveryKey()
    {
        var english = Parse(RegisteredCatalog().GetCatalog("en")!);
        Assert.Equal("plugins.feature.gendesc", GenDescKeys.Namespace);
        var fields = typeof(GenDescKeys).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(field => field.IsLiteral)
            .Select(field => (string)field.GetRawConstantValue()!);

        Assert.NotEmpty(fields);
        foreach (var key in fields)
        {
            Assert.DoesNotContain(GenDescKeys.Namespace, key);
            Assert.True(english.ContainsKey(key), $"Missing key: {key}");
        }
    }

    private static EmbeddedTranslationCatalog RegisteredCatalog()
    {
        var plugin = new GenDescPlugin();
        var registry = new RecordingRegistry();
        plugin.InitializeTranslationRegistry(registry);
        return Assert.IsType<EmbeddedTranslationCatalog>(registry.Registered);
    }

    private sealed class RecordingRegistry : ITranslationRegistry
    {
        public EmbeddedTranslationCatalog? Registered { get; private set; }

        public void RegisterCatalog(EmbeddedTranslationCatalog catalog) => Registered = catalog;
    }

    private static Dictionary<string, string?> Parse(string yaml) =>
        new DeserializerBuilder().WithDuplicateKeyChecking().Build()
            .Deserialize<Dictionary<string, string?>>(yaml);
}
