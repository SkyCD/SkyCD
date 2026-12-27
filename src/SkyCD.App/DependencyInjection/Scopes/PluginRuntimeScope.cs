using SkyCD.App.DependencyInjection.Registrators;
using System;
using System.Collections.Generic;
using System.Linq;
using DryIoc;
using SkyCD.Plugin.Runtime.Managers;

namespace SkyCD.App.DependencyInjection.Scopes;

/// <summary>Owns the replaceable container for discovered plugin capabilities.</summary>
internal static class PluginRuntimeScope
{
    private static readonly Lazy<IContainer> InitialContainer = new(CreateContainer);
    private static IContainer? current;

    internal static IContainer Current => current ?? InitialContainer.Value;

    /// <summary>An embedding host can reuse plugin registrations that are already active.</summary>
    internal static bool HasRegisteredPlugins { get; private set; }

    internal static IReadOnlyCollection<Type> RegisteredServiceTypes =>
        Current.GetServiceRegistrations().Select(static registration => registration.ServiceType).Distinct().ToArray();

    internal static void Refresh()
    {
        var previous = Current;
        current = CreateContainer();
        HasRegisteredPlugins = true;
        previous.Dispose();
    }

    private static IContainer CreateContainer()
    {
        var plugins = ServiceProvider.ResolveHost<PluginManager>().Plugins.ToList();
        var child = ServiceProvider.HostContainer.CreateChild();
        try
        {
            PluginServiceRegistrator.RegisterServices(child, plugins);
            return child;
        }
        catch
        {
            child.Dispose();
            throw;
        }
    }
}
