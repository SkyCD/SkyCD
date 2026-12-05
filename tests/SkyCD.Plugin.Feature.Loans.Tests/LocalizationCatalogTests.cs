using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using SkyCD.Plugin.Feature.Loans.Models;
using Xunit;
using YamlDotNet.Serialization;

namespace SkyCD.Plugin.Feature.Loans.Tests;

public sealed class LocalizationCatalogTests
{
    [Fact]
    public void SupportedCulturesAreEnglishAndLithuanian()
    {
        Assert.Equivalent(new[] { "en", "lt" }, new LoansPlugin().GetSupportedCultures());
    }

    [Fact]
    public void CatalogServesOnlyTheRequestedLanguage()
    {
        var plugin = new LoansPlugin();

        Assert.Contains("Mark as lent", plugin.GetCatalog("en"));
        Assert.DoesNotContain("Pažymėti kaip paskolintą", plugin.GetCatalog("en"));
        Assert.Contains("Pažymėti kaip paskolintą", plugin.GetCatalog("lt"));
    }

    [Fact]
    public void UnknownCultureReturnsNullSoTheHostFallsBackToEnglish()
    {
        Assert.Null(new LoansPlugin().GetCatalog("fr"));
    }

    [Fact]
    public void BlankCultureIsRejected()
    {
        Assert.Throws<ArgumentException>(() => new LoansPlugin().GetCatalog(" "));
    }

    [Fact]
    public void TranslationsMatchTheEmbeddedCatalogs()
    {
        var plugin = new LoansPlugin();
        var translations = plugin.GetTranslations();

        Assert.Equivalent(new[] { "en", "lt" }, translations.Keys);
        Assert.Equal(plugin.GetCatalog("en"), translations["en"]);
        Assert.Equal(plugin.GetCatalog("lt"), translations["lt"]);
    }

    [Fact]
    public void CatalogsParseToIdenticalFlatKeySets()
    {
        var plugin = new LoansPlugin();
        var english = Parse(plugin.GetCatalog("en")!);
        var lithuanian = Parse(plugin.GetCatalog("lt")!);

        Assert.Equivalent(english.Keys, lithuanian.Keys);
        Assert.All(english.Values, value => Assert.NotNull(value));
    }

    [Fact]
    public void EnglishCatalogCoversEveryKey()
    {
        var english = Parse(new LoansPlugin().GetCatalog("en")!);
        const string scope = "plugins.skycd.loans.";
        var fields = typeof(LoansKeys).GetFields(BindingFlags.Public | BindingFlags.Static)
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
