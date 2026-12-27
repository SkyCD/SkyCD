using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using Couchbase.Lite;
using SkyCD.App.Icons;
using SkyCD.Database.CouchbaseLite.Mapping;
using SkyCD.Documents;
using SkyCD.Presentation.ViewModels;
using SkyCD.TestSupport;
using SkyCD.Presentation.Localization;
using SkyCD.UI.Localization;
using Xunit;
using CblDatabase = Couchbase.Lite.Database;
using SkyCD.App.DependencyInjection.Registrators;

namespace SkyCD.App.Tests;

public sealed class LanguagePackTests : IDisposable
{
    private readonly TestWorkspace workspace = new();
    private readonly CultureInfo culture = CultureInfo.CurrentCulture;
    private readonly CultureInfo uiCulture = CultureInfo.CurrentUICulture;
    private readonly CultureInfo? defaultCulture = CultureInfo.DefaultThreadCurrentCulture;
    private readonly CultureInfo? defaultUiCulture = CultureInfo.DefaultThreadCurrentUICulture;

    private string directory => workspace.GetPath("i18n");

    [Fact]
    public void Discovery_LoadsMetadataAndTranslationsFromDisk()
    {
        WritePack("fr", "_name: Français\n_flag: 🇫🇷\ncommon.cancel: Annuler");
        var service = CreateLocalizer(directory);

        var french = Assert.Single(service.GetAvailableLanguages(), language => language.CultureCode == "fr");
        Assert.Equal("Français", french.DisplayName);
        Assert.Equal("🇫🇷", french.Flag);
        service.SetLanguage("fr");
        Assert.Equal("Annuler", service.Get(UiKeys.Cancel));
        Assert.Equal("OK", service.Get(UiKeys.Ok));
    }

    [Theory]
    [InlineData("en", "Expand installed plugins", "Collapse installed plugins", "Expand Marketplace", "Collapse Marketplace")]
    [InlineData("lt", "Išskleisti įdiegtus papildinius", "Suskleisti įdiegtus papildinius", "Išskleisti rinką", "Suskleisti rinką")]
    public void AppPack_ProvidesPluginDisclosureTooltips(
        string cultureName, string installedExpand, string installedCollapse, string marketplaceExpand, string marketplaceCollapse)
    {
        var service = CreateLocalizer();
        var culture = CultureInfo.GetCultureInfo(cultureName);

        Assert.Equal(installedExpand, service.Get("core.window.plugins.installed_expand.tooltip", culture));
        Assert.Equal(installedCollapse, service.Get("core.window.plugins.installed_collapse.tooltip", culture));
        Assert.Equal(marketplaceExpand, service.Get("core.window.plugins.marketplace_expand.tooltip", culture));
        Assert.Equal(marketplaceCollapse, service.Get("core.window.plugins.marketplace_collapse.tooltip", culture));
    }

    [Fact]
    public void Discovery_SkipsMalformedAndEmptyPacksAndKeepsEnglishFallback()
    {
        WritePack("fr", "common.cancel: [invalid");
        WritePack("de", "_name: Deutsch");
        WritePack("lt", "common.cancel: first\ncommon.cancel: duplicate");
        var service = CreateLocalizer(directory);

        Assert.Equal("en", Assert.Single(service.GetAvailableLanguages()).CultureCode);
        service.SetLanguage("fr");
        Assert.Equal("en", service.CurrentCulture.Name);
        Assert.Equal("Cancel", service.Get(UiKeys.Cancel));
    }

    [Fact]
    public void Discovery_DerivesTheFlagOfAnAddedLanguageFromItsCultureCode()
    {
        WritePack("pl", "_name: Polski\ncommon.cancel: Anuluj");
        WritePack("zh-Hans", "_name: 简体中文\ncommon.cancel: 取消");
        var service = CreateLocalizer(directory);

        var languages = service.GetAvailableLanguages();
        Assert.Equal("🇵🇱", languages.Single(language => language.CultureCode == "pl").Flag);
        Assert.Equal(CultureFlags.Unknown, languages.Single(language => language.CultureCode == "zh-Hans").Flag);
    }

    [Fact]
    public void AddedLanguage_ResolvesItsOwnFlagArtwork()
    {
        WritePack("pl", "_name: Polski\ncommon.cancel: Anuluj");
        var service = CreateLocalizer(directory);
        var polish = service.GetAvailableLanguages().Single(language => language.CultureCode == "pl");
        var options = new OptionsDialogViewModel(service);

        var picked = options.Languages.Single(language => language.CultureCode == "pl");
        Assert.Equal(polish.Flag, picked.Flag);
        Assert.Equal("flag-poland", TwemojiFlagArtwork.ResolveIcon(picked.Flag)?.Name);
    }

    [Fact]
    public void MissingDirectory_FallsBackFromPersistedLanguage()
    {
        var service = CreateLocalizer(directory);
        service.SetLanguage("Lithuanian");
        Assert.Equal("en", service.CurrentCulture.Name);
        Assert.Equal("en", Assert.Single(service.GetAvailableLanguages()).CultureCode);
    }

    [Fact]
    public void UserOverride_MergesWithInstalledPack()
    {
        WritePack("fr", "common.cancel: Annuler\ncommon.ok: Accepter");
        var userDirectory = Path.Combine(directory, "user");
        Directory.CreateDirectory(Path.Combine(userDirectory, "fr"));
        File.WriteAllText(Path.Combine(userDirectory, "fr", "custom.yaml"), "common.cancel: Retour");
        var service = CreateLocalizer(directory, userDirectory);
        service.SetLanguage("fr");

        Assert.Equal("Retour", service.Get(UiKeys.Cancel));
        Assert.Equal("Accepter", service.Get(UiKeys.Ok));
    }

    [Theory]
    [InlineData("{0")]
    [InlineData("{9}")]
    public void Format_InvalidEnglishOverrideUsesShippedValueAndReportsTheKey(string invalidTemplate)
    {
        var userDirectory = Path.Combine(workspace.Root, "user");
        Directory.CreateDirectory(Path.Combine(userDirectory, "en"));
        File.WriteAllText(Path.Combine(userDirectory, "en", "override.yaml"),
            $"window.general.rating_star: '{invalidTemplate}'\ncommon.cancel: Back");
        var service = CreateLocalizer(directory, userDirectory);
        service.SetLanguage("en");
        using var output = new StringWriter();
        using var listener = new TextWriterTraceListener(output);
        Trace.Listeners.Add(listener);
        try
        {
            Assert.Equal("2 stars", service.Format(UiKeys.RatingStar, 2));
            Assert.Equal("3 stars", service.Format(UiKeys.RatingStar, 3));
            Assert.Equal("Back", service.Get(UiKeys.Cancel));
            Assert.Contains(UiKeys.RatingStar, output.ToString(), StringComparison.Ordinal);
        }
        finally
        {
            Trace.Listeners.Remove(listener);
        }
    }

    [Fact]
    public void Format_InvalidRegionalTemplateFallsBackToParentOrShowsTheKey()
    {
        WritePack("fr", "window.general.rating_star: '{0} étoiles'\nui.UserOnly: '{0'");
        WritePack("fr-CA", "window.general.rating_star: '{0'");
        var service = CreateLocalizer(directory);
        service.SetLanguage("fr-CA");

        Assert.Equal("2 étoiles", service.Format(UiKeys.RatingStar, 2));
        Assert.Equal("core.ui.UserOnly", service.Format("core.ui.UserOnly", 2));
    }

    [Fact]
    public void ShippedKeyConstants_ResolveInEnglishCatalog()
    {
        var service = CreateLocalizer();
        service.SetCulture(CultureInfo.GetCultureInfo("en"));

        foreach (var type in new[] { typeof(UiKeys), typeof(AppUiKeys), typeof(TextKeys) })
        {
            var keys = type.GetFields(BindingFlags.Public | BindingFlags.Static)
                .Where(field => field.IsLiteral && field.FieldType == typeof(string))
                .Select(field => Assert.IsType<string>(field.GetValue(null)));

            foreach (var key in keys)
            {
                Assert.True(!string.Equals(service.Get(key), key, StringComparison.Ordinal),
                    $"{type.Name} constant '{key}' has no translation in the shipped English catalog.");
            }
        }
    }

    [Fact]
    public void PluginEmptyStateKeys_ResolveInBothShippedLanguagePacks()
    {
        var english = CultureInfo.GetCultureInfo("en");
        var lithuanian = CultureInfo.GetCultureInfo("lt");
        var service = CreateLocalizer();

        var keys = new[] { TextKeys.PluginFilterNoMatches, TextKeys.PluginMarketplaceFilterNoMatches };
        foreach (var key in keys)
        {
            var en = service.Get(key, english);
            var lt = service.Get(key, lithuanian);
            Assert.NotEqual(key, en);
            Assert.NotEqual(key, lt);
            Assert.NotEqual(en, lt);
        }

        // The filter result wording must never reuse the "catalog is empty" sentence.
        Assert.NotEqual(service.Get(TextKeys.PluginCatalogEmpty, english), service.Get(keys[0], english));
        Assert.NotEqual(service.Get(TextKeys.PluginCatalogEmpty, english), service.Get(keys[1], english));
    }

    [Theory]
    [InlineData("en")]
    [InlineData("lt")]
    public void PluginLoadingStateKeys_ResolveToAProgressSentence(string cultureCode)
    {
        var culture = CultureInfo.GetCultureInfo(cultureCode);
        var service = CreateLocalizer();

        var loading = service.Get(AppUiKeys.PluginMarketplaceListLoading, culture);
        Assert.NotEqual(AppUiKeys.PluginMarketplaceListLoading, loading);
        Assert.DoesNotContain("{0}", loading, StringComparison.Ordinal);

        // A scan and a catalog fetch are different waits, so the two lines must not collapse into one.
        Assert.NotEqual(service.Get(AppUiKeys.PluginScanInProgress, culture), loading);
    }

    [Theory]
    [InlineData(false, "en")]
    [InlineData(true, "fr")]
    public void Options_AppliesImmediatelyAndRevertsOnlyOnCancel(bool accepted, string expectedCulture)
    {
        WritePack("fr", "common.cancel: Annuler");
        var service = CreateLocalizer(directory);
        service.SetLanguage("en");
        var options = new OptionsDialogViewModel(service);

        options.SelectedLanguage = options.Languages.Single(language => language.CultureCode == "fr");
        Assert.Equal("Annuler", service.Get(UiKeys.Cancel));
        options.CompleteLanguageSelection(accepted);

        Assert.Equal(expectedCulture, service.CurrentCulture.Name);
        var settings = new AppOptionsDocument { Language = "en" };
        if (accepted)
        {
            settings.Language = options.SelectedLanguage.CultureCode;
        }

        var configuration = new DatabaseConfiguration { Directory = directory };
        using (var writer = new CblDatabase("options", configuration))
        {
            using var document = settings.ToMutableDocument(AppOptionsDocument.DocumentId);
            writer.GetDefaultCollection().Save(document);
        }

        using var reader = new CblDatabase("options", configuration);
        using var savedDocument = reader.GetDefaultCollection().GetDocument(AppOptionsDocument.DocumentId);
        var restoredSettings = savedDocument!.FromDocument<AppOptionsDocument>();
        var restarted = CreateLocalizer(directory);
        restarted.SetLanguage(restoredSettings!.Language);
        Assert.Equal(expectedCulture, restarted.CurrentCulture.Name);
    }

    [Fact]
    public void Options_LanguageChangeKeepsLanguageCategoryOpen()
    {
        var service = LocalizationService.Current;
        var previous = service.CurrentCulture;
        try
        {
            service.SetLanguage("en");
            var options = new OptionsDialogViewModel { SelectedTabIndex = 1 };
            options.SelectedLanguage = options.Languages.Single(language => language.CultureCode == "lt");

            Assert.Equal(1, options.SelectedTabIndex);
            Assert.True(options.ShowLanguageSection);
            Assert.Equal("Atšaukti", service.Get(UiKeys.Cancel));
            options.CompleteLanguageSelection(false);
            Assert.Equal("Cancel", service.Get(UiKeys.Cancel));
        }
        finally
        {
            service.SetCulture(previous);
        }
    }

    private void WritePack(string code, string yaml)
    {
        var path = Path.Combine(directory, code);
        Directory.CreateDirectory(path);
        File.WriteAllText(Path.Combine(path, "ui.yaml"), yaml);
    }

    public void Dispose()
    {
        workspace.Dispose();

        CultureInfo.CurrentCulture = culture;
        CultureInfo.CurrentUICulture = uiCulture;
        CultureInfo.DefaultThreadCurrentCulture = defaultCulture;
        CultureInfo.DefaultThreadCurrentUICulture = defaultUiCulture;
    }

    private static LocalizationService CreateLocalizer(string? languageDirectory = null, string? userDirectory = null)
    {
        var service = new LocalizationService(languageDirectory, userDirectory);
        LocalizationServiceRegistrator.RegisterEmbeddedCatalogs(service);
        return service;
    }
}
