using SkyCD.App.DependencyInjection.Scopes;
using System;
using DryIoc;

namespace SkyCD.App.DependencyInjection;

/// <summary>
/// Runtime container facade with global registration support.
/// </summary>
public static class ServiceProvider
{
    internal static IContainer HostContainer => AppContainer.CreateContainer();

    public static T Resolve<T>()
        where T : notnull
    {
        var pluginService = PluginRuntimeScope.Current.Resolve<T>(IfUnresolved.ReturnDefault);
        return pluginService is not null ? pluginService : HostContainer.Resolve<T>();
    }

    /// <summary>Resolves an application-lifetime service outside the replaceable plugin container.</summary>
    public static T ResolveHost<T>() where T : notnull => HostContainer.Resolve<T>();

    /// <summary>Shares a host service with application and plugin child containers.</summary>
    public static void RegisterInstance<TService>(TService instance)
        where TService : class
    {
        ArgumentNullException.ThrowIfNull(instance);
        HostContainer.RegisterInstance(instance, ifAlreadyRegistered: IfAlreadyRegistered.Replace);
    }

    public static object Resolve(Type serviceType, object? serviceKey = null)
    {
        ArgumentNullException.ThrowIfNull(serviceType);
        return PluginRuntimeScope.Current.Resolve(serviceType, serviceKey: serviceKey, ifUnresolved: IfUnresolved.ReturnDefault)
            ?? HostContainer.Resolve(serviceType, serviceKey: serviceKey);
    }
}
