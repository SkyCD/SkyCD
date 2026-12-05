using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using SkyCD.Plugin.Filter.AiContent.Localization;
using Xunit;
using YamlDotNet.Serialization;

namespace SkyCD.Plugin.Filter.AiContent.Tests;

public sealed class LocalizationCatalogTests
{
    [Fact]
    public void SupportedCulturesAreEnglishAndLithuanian()
    {
        Assert.Equivalent(new[] { "en", "lt" }, new AiContentFilterPlugin().GetSupportedCultures());
    }

    [Fact]
    public void CatalogServesOnlyTheRequestedLanguage()
    {
        var plugin = new AiContentFilterPlugin();

        Assert.Contains("AI filtering", plugin.GetCatalog("en"));
        Assert.DoesNotContain("DI filtravimas", plugin.GetCatalog("en"));
        Assert.Contains("DI filtravimas", plugin.GetCatalog("lt"));
    }

    [Fact]
    public void UnknownCultureReturnsNullSoTheHostFallsBackToEnglish()
    {
        Assert.Null(new AiContentFilterPlugin().GetCatalog("fr"));
    }

    [Fact]
    public void BlankCultureIsRejected()
    {
        Assert.Throws<ArgumentException>(() => new AiContentFilterPlugin().GetCatalog(" "));
    }

    [Fact]
    public void TranslationsMatchTheEmbeddedCatalogs()
    {
        var plugin = new AiContentFilterPlugin();
        var translations = plugin.GetTranslations();

        Assert.Equivalent(new[] { "en", "lt" }, translations.Keys);
        Assert.Equal(plugin.GetCatalog("en"), translations["en"]);
        Assert.Equal(plugin.GetCatalog("lt"), translations["lt"]);
    }

    [Fact]
    public void CatalogsParseToIdenticalFlatKeySets()
    {
        var plugin = new AiContentFilterPlugin();
        var english = Parse(plugin.GetCatalog("en")!);
        var lithuanian = Parse(plugin.GetCatalog("lt")!);

        Assert.Equivalent(english.Keys, lithuanian.Keys);
        Assert.All(english.Values, value => Assert.NotNull(value));
    }

    [Fact]
    public void EnglishCatalogCoversEveryKey()
    {
        var english = Parse(new AiContentFilterPlugin().GetCatalog("en")!);
        const string scope = "plugins.skycd.filter-aicontent.";
        var fields = typeof(AiContentFilterKeys).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(field => field.IsLiteral)
            .Select(field => (string)field.GetRawConstantValue()!);

        Assert.NotEmpty(fields);
        foreach (var key in fields)
        {
            Assert.StartsWith(scope, key);
            Assert.True(english.ContainsKey(key[scope.Length..]), $"Missing key: {key}");
        }
    }

    private static Dictionary<string, string?> Parse(string yaml) =>
        new DeserializerBuilder().WithDuplicateKeyChecking().Build()
            .Deserialize<Dictionary<string, string?>>(yaml);
}
