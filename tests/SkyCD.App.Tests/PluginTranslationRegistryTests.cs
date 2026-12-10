using System;
using System.Globalization;
using Microsoft.Extensions.Logging.Abstractions;
using SkyCD.SDK.Localization;
using SkyCD.Plugin.Runtime.Discovery;
using SkyCD.UI.Localization;
using SkyCD.Presentation.Localization;
using Xunit;

namespace SkyCD.App.Tests;

public class PluginTranslationRegistryTests
{
    [Fact]
    public void Refresh_LoadsLatePluginUsingAlreadySelectedCulture()
    {
        var service = new LocalizationService();
        var originalCulture = CultureInfo.CurrentCulture;
        var originalUiCulture = CultureInfo.CurrentUICulture;
        var originalDefaultCulture = CultureInfo.DefaultThreadCurrentCulture;
        var originalDefaultUiCulture = CultureInfo.DefaultThreadCurrentUICulture;
        try
        {
            service.SetCulture(CultureInfo.GetCultureInfo("lt-LT"));
            var registry = CreateRegistry(service);

            registry.Refresh([Plugin("sample.reader", "Reader")]);

            Assert.Equal("Skaityklė", service.Get("plugins.sample.reader.title"));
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
    public void Refresh_MalformedPluginDoesNotPreventValidPluginLoading()
    {
        var service = new LocalizationService();
        var registry = CreateRegistry(service);

        registry.Refresh([
            Plugin("broken", "Malformed"),
            Plugin("valid", "Valid")
        ]);

        Assert.Equal("plugins.broken.title", service.Get("plugins.broken.title"));
        Assert.Equal("Valid", service.Get("plugins.valid.title", CultureInfo.GetCultureInfo("en")));
    }

    [Fact]
    public void Refresh_MalformedReplacementKeepsLastGoodCatalog()
    {
        var service = new LocalizationService();
        var registry = CreateRegistry(service);
        registry.Refresh([Plugin("sample", "Original")]);

        registry.Refresh([Plugin("sample", "Malformed")]);

        Assert.Equal("Original", service.Get("plugins.sample.title", CultureInfo.GetCultureInfo("en")));
    }

    [Fact]
    public void Refresh_RemovesCatalogForUnloadedPluginAndPreservesActivePlugin()
    {
        var service = new LocalizationService();
        var registry = CreateRegistry(service);
        var retained = Plugin("retained", "Retained");
        registry.Refresh([
            Plugin("removed", "Removed"),
            retained
        ]);

        registry.Refresh([retained]);

        Assert.Equal("plugins.removed.title", service.Get("plugins.removed.title"));
        Assert.Equal("Retained", service.Get("plugins.retained.title", CultureInfo.GetCultureInfo("en")));
    }

    [Fact]
    public void Refresh_DiscardsPartialRegistrationWhenConsumerThrows()
    {
        var service = new LocalizationService();
        var registry = CreateRegistry(service);
        registry.Refresh([Plugin("sample", "Original")]);

        registry.Refresh([Plugin("sample", "Valid", fail: true)]);

        Assert.Equal("Original", service.ForPlugin("sample").Get("title", CultureInfo.GetCultureInfo("en")));
    }

    private static PluginTranslationRegistry CreateRegistry(LocalizationService service) =>
        new(service, NullLogger<PluginTranslationRegistry>.Instance);

    private static DiscoveredPlugin Plugin(string id, string catalog, bool fail = false) => new()
    {
        Id = id,
        Name = id,
        Version = new Version(1, 0),
        MinHostVersion = new Version(1, 0),
        FileName = id + ".dll",
        Capabilities = [new TranslationCapability(catalog, fail)]
    };

    private sealed class TranslationCapability(string catalog, bool fail) :
        SkyCD.SDK.Capabilities.IPluginCapability, ITranslationRegistryConsumer
    {
        public void InitializeTranslationRegistry(ITranslationRegistry registry)
        {
            registry.RegisterCatalog(new EmbeddedTranslationCatalog(GetType().Assembly,
                $"SkyCD.App.Tests.TranslationFixtures.{catalog}."));
            if (fail)
            {
                throw new InvalidOperationException("Registration failed.");
            }
        }
    }
}
