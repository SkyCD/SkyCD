using System;
using DryIoc;
using SkyCD.Core.DependencyInjection;
using SkyCD.Presentation.Localization;
using SkyCD.UI.Localization;

namespace SkyCD.App.DependencyInjection;

internal static class AppContainer
{
    private static readonly Lazy<IContainer> HostContainer = new(() =>
    {
        var container = ServiceProvider.HostContainer;
        var localizer = container.Resolve<LocalizationService>();
        localizer.RegisterEmbeddedCoreCatalog(typeof(AppContainer).Assembly, "SkyCD.App.Translations.");
        localizer.RegisterEmbeddedCoreCatalog(typeof(AppUiKeys).Assembly, "SkyCD.Presentation.Translations.");
        return container;
    });

    /// <summary>
    /// Returns the process-owned host container or creates a desktop scope owned by the caller.
    /// </summary>
    public static IContainer CreateContainer(bool desktop = false)
    {
        var host = HostContainer.Value;
        if (!desktop)
        {
            return host;
        }

        DesktopServiceRegistrator.RegisterHostServices(host);
        return ServiceProvider.RegisterChildContainer(DesktopServiceRegistrator.RegisterServices);
    }
}
