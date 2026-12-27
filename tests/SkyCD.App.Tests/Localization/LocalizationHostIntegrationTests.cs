using SkyCD.Core.Localization;
using System;
using System.Globalization;
using System.Linq;
using DryIoc;
using Microsoft.Extensions.Logging.Abstractions;
using SkyCD.App.DependencyInjection;
using SkyCD.App.DependencyInjection.Registrators;
using SkyCD.App.DependencyInjection.Scopes;
using SkyCD.Core.Versioning;
using SkyCD.Database.CouchbaseLite;
using SkyCD.Plugin.Host.SettingsFixture;
using SkyCD.Plugin.Runtime.Factories;
using SkyCD.SDK.Localization;
using SkyCD.Presentation.ViewModels;
using SkyCD.UI.Localization;
using SkyCD.TestSupport;
using SkyCD.Presentation.Localization;
using Xunit;

namespace SkyCD.App.Tests;

public sealed class LocalizationHostIntegrationTests
{
    [Fact]
    public void SharedHostLocalization_IsAvailableInDesktopAndCliScopesAfterPluginRefresh()
    {
        var localizer = ServiceProvider.ResolveHost<ILocalizationService>();
        Assert.Same(LocalizationService.Current, localizer);
        Assert.Equal("Catalog password", localizer.Get(AppUiKeys.CatalogPasswordTitle, CultureInfo.GetCultureInfo("en")));
        using var desktop = AppContainer.CreateContainer(AppContainerKind.Desktop);
        desktop.Register<LocalizationConsumer>();
        using var cli = AppContainer.CreateContainer(AppContainerKind.Cli);
        cli.Register<LocalizationConsumer>();

        Assert.Same(LocalizationService.Current, desktop.Resolve<LocalizationConsumer>().Service);
        Assert.Same(LocalizationService.Current, cli.Resolve<LocalizationConsumer>().Service);
        Assert.Same(LocalizationService.Current, ServiceProvider.Resolve<ILocalizationService>());

        PluginRuntimeScope.Refresh();

        Assert.Same(localizer, desktop.Resolve<LocalizationConsumer>().Service);
        Assert.Same(localizer, cli.Resolve<LocalizationConsumer>().Service);
        Assert.Same(localizer, ServiceProvider.Resolve<ILocalizationService>());
    }

    [Fact]
    public void EmbeddedHostCatalogSuppliesAppStringsWithoutInstalledLanguagePacks()
    {
        var service = new LocalizationService(languageDirectory: string.Empty);
        SkyCD.Tests.HostTranslationSetup.RegisterControlCatalog(service);
        var english = CultureInfo.GetCultureInfo("en");

        Assert.Equal(AppUiKeys.CatalogPasswordTitle, service.Get(AppUiKeys.CatalogPasswordTitle, english));

        CoreTranslations.Register(service);
        service.RegisterEmbeddedCoreCatalog(typeof(AppUiKeys).Assembly, "SkyCD.Presentation.Translations.");

        Assert.Equal("Catalog password", service.Get(AppUiKeys.CatalogPasswordTitle, english));
        Assert.Equal("Cancel", service.Get(UiKeys.Cancel, english));
    }

    [Fact]
    public void ConstructorLookupFollowsPluginRegistrationAndLanguageChanges()
    {
        var service = new LocalizationService();
        var originalCulture = CultureInfo.CurrentCulture;
        var originalUiCulture = CultureInfo.CurrentUICulture;
        var originalDefaultCulture = CultureInfo.DefaultThreadCurrentCulture;
        var originalDefaultUiCulture = CultureInfo.DefaultThreadCurrentUICulture;
        try
        {
            service.SetCulture(CultureInfo.GetCultureInfo("en"));
            ILocalizationScope? injected = null;
            using var workspace = new TestWorkspace();
            using var database = new DatabaseManager();
            database.Connect("default", workspace.Root);
            using var container = new Container();
            container.RegisterInstance(database, setup: Setup.With(preventDisposal: true));
            container.RegisterInstance(new HostVersionProvider());
            new PluginServiceRegistrator().RegisterServices(container);
            var factory = container.Resolve<DiscoveredPluginFactory>();
            container.RegisterInstance<PluginTranslationResolver>(namespaceName =>
            {
                Assert.Equal(FixtureConfigurationCapability.TranslationDomain, namespaceName);
                injected = service.ForNamespace(namespaceName);
                return (key => injected.Get(key), (key, arguments) => injected.Format(key, arguments));
            });
            var plugin = factory.BuildFromAssembly(typeof(FixtureConfigurationCapability).Assembly);
            var capability = Assert.Single(plugin.Capabilities.OfType<FixtureConfigurationCapability>());
            var registry = new PluginTranslationRegistry(service, NullLogger<PluginTranslationRegistry>.Instance);

            Assert.Contains(capability.MenuContributions, entry => entry.Title == FixtureConfigurationCapability.CommandTitleKey);

            registry.Refresh([plugin]);
            var english = service.ForNamespace(FixtureConfigurationCapability.TranslationDomain).Get(FixtureConfigurationCapability.CommandTitleKey);
            Assert.NotEqual(FixtureConfigurationCapability.CommandTitleKey, english);
            Assert.Contains(capability.MenuContributions, entry => entry.Title == english);

            service.SetCulture(CultureInfo.GetCultureInfo("lt"));
            var lithuanian = service.ForNamespace(FixtureConfigurationCapability.TranslationDomain).Get(FixtureConfigurationCapability.CommandTitleKey);
            Assert.NotEqual(english, lithuanian);
            Assert.Contains(capability.MenuContributions, entry => entry.Title == lithuanian);

            service.SetCulture(CultureInfo.GetCultureInfo("fr"));
            Assert.Contains(capability.MenuContributions, entry => entry.Title == english);

            Assert.NotNull(injected);
            Assert.Equal("message.missing", injected.Get("message.missing"));
            Assert.Equal("message.missing", injected.Format("message.missing", 42));

            registry.Refresh([]);
            Assert.Contains(capability.MenuContributions, entry => entry.Title == FixtureConfigurationCapability.CommandTitleKey);
        }
        finally
        {
            CultureInfo.CurrentCulture = originalCulture;
            CultureInfo.CurrentUICulture = originalUiCulture;
            CultureInfo.DefaultThreadCurrentCulture = originalDefaultCulture;
            CultureInfo.DefaultThreadCurrentUICulture = originalDefaultUiCulture;
        }
    }

    [Fact]
    public void HeadlessDiscoveryActivatesCapabilitiesThatRequestTranslations()
    {
        var plugin = new DiscoveredPluginFactory().BuildFromAssembly(typeof(FixtureConfigurationCapability).Assembly);
        var capability = Assert.Single(plugin.Capabilities.OfType<FixtureConfigurationCapability>());

        Assert.Contains(capability.MenuContributions, entry => entry.Title == FixtureConfigurationCapability.CommandTitleKey);
    }

    [Theory]
    [InlineData("Veiksmai")]
    [InlineData("Atnaujinti")]
    public void SettingsSearch_FindsPluginActionsUsingTranslatedLabels(string search)
    {
        var service = LocalizationService.Current;
        var originalServiceCulture = service.CurrentCulture;
        var originalCulture = CultureInfo.CurrentCulture;
        var originalUiCulture = CultureInfo.CurrentUICulture;
        var originalDefaultCulture = CultureInfo.DefaultThreadCurrentCulture;
        var originalDefaultUiCulture = CultureInfo.DefaultThreadCurrentUICulture;
        try
        {
            service.SetCulture(CultureInfo.GetCultureInfo("lt"));
            var viewModel = new OptionsDialogViewModel(["English", "Lithuanian"])
            {
                SettingsSearchText = search
            };

            Assert.True(viewModel.ShowPluginActionsSection);
            Assert.True(viewModel.HasVisibleCategoryContent);
            Assert.False(viewModel.ShowNoSearchResults);
        }
        finally
        {
            service.SetCulture(originalServiceCulture);
            CultureInfo.CurrentCulture = originalCulture;
            CultureInfo.CurrentUICulture = originalUiCulture;
            CultureInfo.DefaultThreadCurrentCulture = originalDefaultCulture;
            CultureInfo.DefaultThreadCurrentUICulture = originalDefaultUiCulture;
        }
    }

    public sealed class LocalizationConsumer(ILocalizationService service)
    {
        public ILocalizationService Service { get; } = service;
    }
}
