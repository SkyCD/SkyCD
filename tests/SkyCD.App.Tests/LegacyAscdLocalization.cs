using System.Globalization;
using System.Linq;
using Microsoft.Extensions.Logging.Abstractions;
using SkyCD.Plugin.FileFormat.LegacySkyCD;
using SkyCD.Plugin.Runtime.Factories;
using SkyCD.UI.Localization;

namespace SkyCD.App.Tests;

internal static class LegacyAscdLocalization
{
    internal static LegacyAscdPlugin CreateReader(string? cultureName)
    {
        if (cultureName is null)
        {
            return new DiscoveredPluginFactory().BuildFromAssembly(typeof(LegacyAscdPlugin).Assembly)
                .Capabilities.OfType<LegacyAscdPlugin>().Single();
        }

        var localizer = new LocalizationService();
        var originalCulture = CultureInfo.CurrentCulture;
        var originalUiCulture = CultureInfo.CurrentUICulture;
        var originalDefaultCulture = CultureInfo.DefaultThreadCurrentCulture;
        var originalDefaultUiCulture = CultureInfo.DefaultThreadCurrentUICulture;
        try
        {
            localizer.SetCulture(CultureInfo.GetCultureInfo(cultureName));
        }
        finally
        {
            CultureInfo.DefaultThreadCurrentCulture = originalDefaultCulture;
            CultureInfo.DefaultThreadCurrentUICulture = originalDefaultUiCulture;
            CultureInfo.CurrentCulture = originalCulture;
            CultureInfo.CurrentUICulture = originalUiCulture;
        }

        var factory = new DiscoveredPluginFactory(resolveTranslations: namespaceName =>
            new ScopedTranslationProvider(localizer.ForNamespace(namespaceName)));
        var plugin = factory.BuildFromAssembly(typeof(LegacyAscdPlugin).Assembly);
        new PluginTranslationRegistry(localizer, NullLogger<PluginTranslationRegistry>.Instance).Refresh([plugin]);
        return plugin.Capabilities.OfType<LegacyAscdPlugin>().Single();
    }
}
