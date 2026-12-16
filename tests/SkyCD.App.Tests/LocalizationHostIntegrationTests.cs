using SkyCD.Core.Localization;
using System;
using System.Globalization;
using System.Linq;
using DryIoc;
using Microsoft.Extensions.Logging.Abstractions;
using SkyCD.Core.DependencyInjection;
using SkyCD.Core.DependencyInjection.Registrators;
using SkyCD.Core.Versioning;
using SkyCD.Database.CouchbaseLite;
using SkyCD.Plugin.Feature.Loans;
using SkyCD.Plugin.Feature.Loans.Models;
using SkyCD.Plugin.Runtime.Factories;
using SkyCD.SDK.Localization;
using SkyCD.Presentation.ViewModels;
using SkyCD.UI.Components.Localization;
using SkyCD.UI.Localization;
using SkyCD.TestSupport;
using SkyCD.Presentation.Localization;
using Xunit;

namespace SkyCD.App.Tests;

public sealed class LocalizationHostIntegrationTests
{
    [Fact]
    public void SharedHostRegistration_IsAvailableToSiblingContainersAndPluginRefresh()
    {
        ServiceProvider.RegisterInstance<ILocalizationService>(LocalizationService.Current);
        using var application = ServiceProvider.RegisterChildContainer(static registrator =>
            registrator.Register<LocalizationConsumer>());
        using var sibling = ServiceProvider.RegisterChildContainer(static registrator =>
            registrator.Register<LocalizationConsumer>());

        Assert.Same(LocalizationService.Current, application.Resolve<LocalizationConsumer>().Service);
        Assert.Same(LocalizationService.Current, sibling.Resolve<LocalizationConsumer>().Service);
        Assert.Same(LocalizationService.Current, ServiceProvider.Resolve<ILocalizationService>());

        ServiceProvider.ReregisterPluginsService();

        Assert.Same(LocalizationService.Current, ServiceProvider.Resolve<ILocalizationService>());
    }

    [Fact]
    public void EmbeddedHostCatalogSuppliesAppStringsWithoutInstalledLanguagePacks()
    {
        var service = new LocalizationService(languageDirectory: string.Empty);
        ComponentTranslations.Register(service);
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
                Assert.Equal(LoansKeys.Namespace, namespaceName);
                injected = service.ForNamespace(namespaceName);
                return (key => injected.Get(key), (key, arguments) => injected.Format(key, arguments));
            });
            var plugin = factory.BuildFromAssembly(typeof(LoansPlugin).Assembly);
            var loans = Assert.Single(plugin.Capabilities.OfType<LoansPlugin>());
            var registry = new PluginTranslationRegistry(service, NullLogger<PluginTranslationRegistry>.Instance);

            Assert.Contains(loans.GetMenuContributions(), entry => entry.Title == LoansKeys.MarkLent);

            registry.Refresh([plugin]);
            var english = service.ForNamespace(LoansKeys.Namespace).Get(LoansKeys.MarkLent);
            Assert.NotEqual(LoansKeys.MarkLent, english);
            Assert.Contains(loans.GetMenuContributions(), entry => entry.Title == english);

            service.SetCulture(CultureInfo.GetCultureInfo("lt"));
            var lithuanian = service.ForNamespace(LoansKeys.Namespace).Get(LoansKeys.MarkLent);
            Assert.NotEqual(english, lithuanian);
            Assert.Contains(loans.GetMenuContributions(), entry => entry.Title == lithuanian);

            service.SetCulture(CultureInfo.GetCultureInfo("fr"));
            Assert.Contains(loans.GetMenuContributions(), entry => entry.Title == english);

            Assert.NotNull(injected);
            Assert.Equal("message.missing", injected.Get("message.missing"));
            Assert.Equal("message.missing", injected.Format("message.missing", 42));

            registry.Refresh([]);
            Assert.Contains(loans.GetMenuContributions(), entry => entry.Title == LoansKeys.MarkLent);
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
        var plugin = new DiscoveredPluginFactory().BuildFromAssembly(typeof(LoansPlugin).Assembly);
        var loans = Assert.Single(plugin.Capabilities.OfType<LoansPlugin>());

        Assert.Contains(loans.GetMenuContributions(), entry => entry.Title == LoansKeys.MarkLent);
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
