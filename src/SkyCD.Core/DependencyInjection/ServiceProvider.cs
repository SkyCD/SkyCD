using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using DryIoc;
using SkyCD.Core.DependencyInjection.Registrators;
using SkyCD.Plugin.Runtime.Discovery;
using SkyCD.Plugin.Runtime.Managers;

namespace SkyCD.Core.DependencyInjection;

/// <summary>
/// Runtime container facade with global registration support.
/// </summary>
public static class ServiceProvider
{
    private static readonly IContainer MainContainer;
    private static readonly Lazy<IContainer> InitialPluginContainer = new(() =>
        CreatePluginsChildContainer(ResolveHost<PluginManager>().Plugins.ToList()));
    private static IContainer? _pluginServiceProvider;
    private static IContainer PluginContainer => _pluginServiceProvider ?? InitialPluginContainer.Value;
    private static bool pluginsRegistered;

    static ServiceProvider()
    {
        var mainContainer = new DryIoc.Container();
        MainContainer = mainContainer;

        AddRegistrator<CommonRuntimeServiceRegistrator>();
        AddRegistrator<CouchbaseServiceRegistrator>();
        AddRegistrator<PluginServiceRegistrator>();
    }

    /// <summary>
    /// True once a host registered discovered plugins with their capability services. In-process helpers such
    /// as the CLI bridge must reuse that registration instead of swapping the container below the host.
    /// </summary>
    public static bool ArePluginsRegistered => pluginsRegistered;

    public static void ReregisterPluginsService()
    {
        var oldPluginServiceProvider = PluginContainer;
        _pluginServiceProvider = CreatePluginsChildContainer(ResolveHost<PluginManager>().Plugins.ToList());
        pluginsRegistered = true;
        oldPluginServiceProvider.Dispose();
    }

    private static IContainer CreatePluginsChildContainer(IReadOnlyList<DiscoveredPlugin> plugins)
    {
        var child = MainContainer.CreateChild();
        PluginServiceRegistrator.RegisterServices(child, plugins);

        return child;
    }

    private static void AddRegistrator<TRegistrator>()
        where TRegistrator : new()
    {
        var registrator = new TRegistrator();
        var registerMethod = typeof(TRegistrator).GetMethod(
            "RegisterServices",
            BindingFlags.Instance | BindingFlags.Public,
            [typeof(IRegistrator)]);
        if (registerMethod is null)
        {
            throw new InvalidOperationException(
                $"Registrator {typeof(TRegistrator).FullName} must expose RegisterServices(IRegistrator).");
        }

        registerMethod.Invoke(registrator, [MainContainer]);
    }

    public static T Resolve<T>()
        where T : notnull
    {
        var pluginService = PluginContainer.Resolve<T>(IfUnresolved.ReturnDefault);
        return pluginService is not null ? pluginService : MainContainer.Resolve<T>();
    }

    /// <summary>Resolves an application-lifetime service outside the replaceable plugin container.</summary>
    public static T ResolveHost<T>() where T : notnull => MainContainer.Resolve<T>();

    /// <summary>
    /// Service types the plugin runtime container provides. The app-scope container is a sibling of the plugin
    /// container and cannot see these registrations, so hosts must resolve them through this facade.
    /// </summary>
    internal static IReadOnlyCollection<Type> PluginRuntimeServiceTypes =>
        PluginContainer.GetServiceRegistrations()
            .Select(static registration => registration.ServiceType)
            .Where(static type => type is not null)
            .Distinct()
            .ToArray();

    public static IContainer RegisterChildContainer(Action<IRegistrator> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        // Resolve runtime dependencies from the host before a child can resolve them.
        _ = PluginContainer;
        var child = MainContainer.CreateChild();
        configure(child);
        return child;
    }

    /// <summary>Registers a singleton shared by host and child containers.</summary>
    public static void RegisterHostSingleton<TService>(Func<TService> factory)
        where TService : class
    {
        ArgumentNullException.ThrowIfNull(factory);
        MainContainer.RegisterDelegate<TService>(_ => factory(), Reuse.Singleton);
    }

    /// <summary>Shares a host service with application and plugin child containers.</summary>
    public static void RegisterInstance<TService>(TService instance)
        where TService : class
    {
        ArgumentNullException.ThrowIfNull(instance);
        MainContainer.RegisterInstance(instance, ifAlreadyRegistered: IfAlreadyRegistered.Replace);
    }

    public static object Resolve(Type serviceType, object? serviceKey = null)
    {
        ArgumentNullException.ThrowIfNull(serviceType);
        return PluginContainer.Resolve(serviceType, serviceKey: serviceKey, ifUnresolved: IfUnresolved.ReturnDefault)
            ?? MainContainer.Resolve(serviceType, serviceKey: serviceKey);
    }
}

