using SkyCD.App.DependencyInjection;
using SkyCD.App.DependencyInjection.Scopes;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using DryIoc;
using SkyCD.Plugin.Host.Media;
using Xunit;

namespace SkyCD.App.Tests;

/// <summary>
/// Issue #3293: startup resolved <see cref="MediaExtensionManager"/> from the app-scope container, but the
/// manager is registered only in the plugin runtime container. The app-scope container is a sibling of that
/// container and cannot see its registrations, so the resolution failed with
/// <c>Error.UnableToResolveUnknownService</c> and SkyCD aborted before the main window opened.
/// Plugin runtime services must be resolved through the <see cref="ServiceProvider"/> facade, which prefers the
/// plugin runtime container and therefore returns the instance the media pipeline uses.
/// </summary>
public sealed class PluginRuntimeContainerScopeIntegrationTests : IDisposable
{
    private static readonly Regex AppContainerResolve = new(
        @"(?<![A-Za-z0-9_])appServiceProvider!?\.Resolve(?:<\s*(?<type>[A-Za-z0-9_.]+)\s*>|\(\s*typeof\(\s*(?<type>[A-Za-z0-9_.]+)\s*\)\s*\))",
        RegexOptions.Compiled);

    private readonly IContainer appContainer = AppContainer.CreateContainer(AppContainerKind.Desktop);

    public void Dispose() => appContainer.Dispose();

    [Fact]
    public void MediaExtensionManager_IsOwnedByThePluginRuntimeContainerOnly()
    {
        Assert.False(appContainer.IsRegistered(typeof(MediaExtensionManager)));
        Assert.NotNull(ServiceProvider.Resolve<MediaExtensionManager>());
    }

    [Fact]
    public void AppSources_NeverResolvePluginRuntimeServicesFromTheAppContainer()
    {
        var pluginRuntimeOnly = PluginRuntimeOnlyServiceNames();

        // The manager under test must be part of the plugin runtime surface, otherwise the guard proves nothing.
        Assert.Contains(typeof(MediaExtensionManager).Name, pluginRuntimeOnly);

        var offenders = new List<string>();
        foreach (var file in Directory.EnumerateFiles(
                     Path.Combine(FindRepoRoot(), "src", "SkyCD.App"), "*.cs", SearchOption.AllDirectories))
        {
            var source = File.ReadAllText(file);
            foreach (Match match in AppContainerResolve.Matches(source))
            {
                var name = match.Groups["type"].Value;
                var simpleName = name[(name.LastIndexOf('.') + 1)..];
                if (pluginRuntimeOnly.Contains(simpleName))
                {
                    offenders.Add($"{Path.GetRelativePath(FindRepoRoot(), file)}: {name}");
                }
            }
        }

        Assert.Empty(offenders);
    }

    /// <summary>Names of the services the plugin runtime container owns and the app container cannot see.</summary>
    private HashSet<string> PluginRuntimeOnlyServiceNames() =>
        PluginRuntimeScope.RegisteredServiceTypes
            .Where(type => !appContainer.IsRegistered(type))
            .Select(static type => type.Name)
            .ToHashSet(StringComparer.Ordinal);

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
