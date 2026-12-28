using SkyCD.App.DependencyInjection.Registrators;
using SkyCD.App.DependencyInjection.Scopes;
using System;
using DryIoc;
using SkyCD.UI.Localization;

namespace SkyCD.App.DependencyInjection;

internal static class AppContainer
{
    private static readonly Lazy<IContainer> HostContainer = new(() =>
    {
        var container = new Container();
        new CommonRuntimeServiceRegistrator().RegisterServices(container);
        new CouchbaseServiceRegistrator().RegisterServices(container);
        new PluginServiceRegistrator().RegisterServices(container);
        LocalizationServiceRegistrator.RegisterServices(container);
        BuiltInMenuActionRegistrator.RegisterServices(container);
        BuiltInToolbarRegistrator.RegisterServices(container);
        // Avalonia bindings read LocalizationService.Current, so load the catalogs during host startup.
        container.Resolve<ILocalizationService>();
        return container;
    });

    /// <summary>
    /// Returns the process-owned host container or creates a desktop or CLI scope owned by the caller.
    /// </summary>
    public static IContainer CreateContainer(AppContainerKind kind = AppContainerKind.Host)
    {
        var host = HostContainer.Value;
        return kind switch
        {
            AppContainerKind.Host => host,
            AppContainerKind.Desktop => CreateDesktopContainer(host),
            AppContainerKind.Cli => CreateChildContainer(host, new CliRuntimeServiceRegistrator().RegisterServices),
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };
    }

    private static IContainer CreateDesktopContainer(IContainer host)
    {
        DesktopServiceRegistrator.RegisterHostServices(host);
        return CreateChildContainer(host, DesktopServiceRegistrator.RegisterServices);
    }

    private static IContainer CreateChildContainer(IContainer host, Action<IRegistrator> registerServices)
    {
        // Initialize runtime dependencies in the host before a child can resolve them.
        _ = PluginRuntimeScope.Current;
        var child = host.CreateChild();
        try
        {
            registerServices(child);
            return child;
        }
        catch
        {
            child.Dispose();
            throw;
        }
    }
}
