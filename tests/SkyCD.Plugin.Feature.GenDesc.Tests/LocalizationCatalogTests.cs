using SkyCD.TestSupport;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using SkyCD.Plugin.Feature.GenDesc.Localization;
using SkyCD.Plugin.Feature.GenDesc.Exceptions;
using SkyCD.SDK.Localization;
using SkyCD.UI.Localization;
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

    [Fact]
    public void ExceptionLookupUsesGenDescCatalogAndPreservesDetails()
    {
        var previousCulture = CultureInfo.CurrentUICulture;
        LocalizationService localizer;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("lt");
            localizer = new LocalizationService();
        }
        finally
        {
            CultureInfo.CurrentUICulture = previousCulture;
        }

        localizer.Register(GenDescKeys.Namespace, RegisteredCatalog().GetCatalog);
        var externalFailure = new TemplateSyntaxException("bad token");
        var templateFailure = new TemplateStorageException("the template directory is not configured",
            "directory_not_configured");

        Assert.Equal("Šablono sintaksės klaida: bad token", GenDescKeys.DescribeException(externalFailure, localizer));
        Assert.Equal("Šablonų saugyklos klaida: nenustatytas šablonų katalogas.",
            GenDescKeys.DescribeException(templateFailure, localizer));
        Assert.Equal("Template storage error: the template directory is not configured.", templateFailure.Message);
    }

    [Fact]
    public void TranslationFailureUsesTheProviderCatalogAndKeepsTheOriginalDiagnostic()
    {
        var previousCulture = CultureInfo.CurrentUICulture;
        LocalizationService localizer;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("lt");
            localizer = new LocalizationService();
        }
        finally
        {
            CultureInfo.CurrentUICulture = previousCulture;
        }

        localizer.Register(GenDescKeys.Namespace, RegisteredCatalog().GetCatalog);
        var diagnostic = new TranslationProviderTestException();
        var exception = new GenDescGenerationException(diagnostic);
        Assert.Same(diagnostic, exception.InnerException);
        Assert.Equal("„GenDesc“ nepavyko sugeneruoti rezultato: vertimo teikėjui nepavyko įvykdyti užklausos.",
            GenDescKeys.DescribeException(exception, localizer));

        const string providerNamespace = "plugins.feature.translation";
        var key = ExceptionTranslationKey.FromType(diagnostic.GetType());
        localizer.Register(providerNamespace, culture => culture == "lt"
            ? $"{key}: Vertimo užklausos laikas baigėsi."
            : null);
        localizer.RegisterPluginNamespace(GenDescPlugin.TranslationProviderId, providerNamespace);

        Assert.Equal("Vertimo užklausos laikas baigėsi.", GenDescKeys.DescribeException(exception, localizer));
    }

    private sealed class TranslationProviderTestException() : InvalidOperationException("Provider diagnostic detail.");

    private static EmbeddedTranslationCatalog RegisteredCatalog()
    {
        return Assert.Single(TestTranslationRegistry.Collect(registry =>
            new GenDescPlugin(TestHostDialogService.Instance, registry: registry)));
    }

    private static Dictionary<string, string?> Parse(string yaml)
    {
        var parsed = new DeserializerBuilder().WithDuplicateKeyChecking().Build()
            .Deserialize<Dictionary<string, object?>>(yaml);
        var flat = new Dictionary<string, string?>(StringComparer.Ordinal);
        Flatten(parsed, null, flat);
        return flat;
    }

    private static void Flatten(IDictionary<string, object?> node, string? prefix, Dictionary<string, string?> flat)
    {
        foreach (var pair in node)
        {
            var key = prefix is null ? pair.Key : prefix + "." + pair.Key;
            if (pair.Value is IDictionary<object, object> children)
            {
                var nested = new Dictionary<string, object?>(StringComparer.Ordinal);
                foreach (var child in children)
                {
                    nested.Add((string)child.Key, child.Value);
                }

                Flatten(nested, key, flat);
            }
            else
            {
                flat[key] = pair.Value?.ToString();
            }
        }
    }
}
