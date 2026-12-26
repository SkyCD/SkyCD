using SkyCD.App.DependencyInjection;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using DryIoc;
using SkyCD.App.Views;
using SkyCD.Core.DependencyInjection;
using Xunit;

namespace SkyCD.App.Tests;

/// <summary>
/// Issue #2557: Options resolved app-scope services through the static <see cref="ServiceProvider"/>
/// facade, which only sees the host and plugin containers, so opening the dialog failed with
/// <c>Error.UnableToResolveUnknownService</c>.
/// </summary>
public sealed class OptionsContainerScopeIntegrationTests : IDisposable
{
    private static readonly Regex StaticResolve = new(
        @"(?<![A-Za-z0-9_.])ServiceProvider\.Resolve<\s*(?<type>[A-Za-z0-9_.]+)\s*>",
        RegexOptions.Compiled);

    private readonly IContainer appContainer = AppContainer.CreateContainer(desktop: true);
    private readonly IContainer hostContainer = ServiceProvider.RegisterChildContainer(static _ => { });

    public void Dispose()
    {
        appContainer.Dispose();
        hostContainer.Dispose();
    }

    /// <summary>Services registered in the app child container and therefore invisible to the facade.</summary>
    private IReadOnlyCollection<Type> AppScopedServices =>
        appContainer.GetServiceRegistrations()
            .Select(static registration => registration.ServiceType)
            .Where(type => !hostContainer.IsRegistered(type))
            .ToArray();

    [Fact]
    public void AppContainer_ResolvesEveryMainWindowDependency()
    {
        var parameters = typeof(MainWindow).GetConstructors().Single().GetParameters();

        var unregistered = parameters
            .Where(parameter => !appContainer.IsRegistered(parameter.ParameterType))
            .Select(parameter => $"{parameter.ParameterType.Name} {parameter.Name}")
            .ToArray();

        Assert.Empty(unregistered);
    }

    [Fact]
    public void AppContainer_ExposesTheExternalPluginRemovalServiceToOptions()
    {
        Assert.Contains(typeof(SkyCD.Presentation.Plugins.IExternalPluginRemovalService), AppScopedServices);
        Assert.True(appContainer.IsRegistered(typeof(SkyCD.Presentation.Plugins.IExternalPluginRemovalService)));
        Assert.True(appContainer.IsRegistered(typeof(SkyCD.Core.Plugins.Installation.ConfiguredPluginInstaller)));
    }

    [Fact]
    public void AppSources_NeverResolveAppScopedServicesFromTheStaticFacade()
    {
        var appScoped = AppScopedServices
            .ToDictionary(type => type.Name, type => type, StringComparer.Ordinal);
        var offenders = new List<string>();

        foreach (var file in Directory.EnumerateFiles(
                     Path.Combine(FindRepoRoot(), "src", "SkyCD.App"), "*.cs", SearchOption.AllDirectories))
        {
            var source = File.ReadAllText(file);
            foreach (Match match in StaticResolve.Matches(source))
            {
                var name = match.Groups["type"].Value;
                var simpleName = name[(name.LastIndexOf('.') + 1)..];
                if (appScoped.ContainsKey(simpleName))
                {
                    offenders.Add($"{Path.GetRelativePath(FindRepoRoot(), file)}: {name}");
                }
            }
        }

        Assert.Empty(offenders);
    }

    private static string FindRepoRoot()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current is not null)
        {
            if (File.Exists(Path.Combine(current.FullName, "SkyCD.slnx")))
            {
                return current.FullName;
            }

            current = current.Parent;
        }

        throw new DirectoryNotFoundException("Repository root with SkyCD.slnx was not found.");
    }
}
