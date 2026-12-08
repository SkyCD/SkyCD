using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;
using System.Threading;
using Microsoft.Extensions.Logging;
using SkyCD.Plugin.Runtime.Loading;
using SkyCD.SDK.Capabilities;

namespace SkyCD.Plugin.Runtime.Factories;

public sealed class AssembliesListFactory(ILogger<AssembliesListFactory> logger)
{
    /// <summary>Contexts created by the last <see cref="BuildFromPaths"/> call, one per plugin folder.</summary>
    public IReadOnlyCollection<PluginLoadContext> LoadedContexts { get; private set; } = [];

    public IReadOnlyCollection<Assembly> BuildFromPaths(
        IEnumerable<string> directories,
        CancellationToken cancellationToken = default)
    {
        var assemblies = new List<Assembly>();
        var contexts = new List<PluginLoadContext>();
        var installedPlugins = new Dictionary<string, WeakReference<Assembly>>(StringComparer.OrdinalIgnoreCase);

        foreach (var directory in directories.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!Directory.Exists(directory))
            {
                logger.LogWarning("Plugin directory not found: {Directory}", directory);
                continue;
            }

            try
            {
                var resolver = CreateMetadataResolver(directory, cancellationToken);
                foreach (var unreadable in PluginEntryScanner.FindUnreadableAssemblyPaths(directory, cancellationToken))
                {
                    logger.LogWarning("Skipped '{AssemblyPath}' while scanning plugin assemblies.",
                        unreadable);
                }

                BuildFromDirectory(directory, resolver, assemblies, contexts, installedPlugins, cancellationToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                logger.LogWarning(exception, "Skipped plugin directory '{Directory}' while scanning assemblies.",
                    directory);
            }
        }

        LoadedContexts = contexts;
        return assemblies;
    }

    private void BuildFromDirectory(
        string directory,
        PathAssemblyResolver resolver,
        List<Assembly> assemblies,
        List<PluginLoadContext> contexts,
        Dictionary<string, WeakReference<Assembly>> installedPlugins,
        CancellationToken cancellationToken)
    {
        // Same-named entries in DIFFERENT folders must all load (side-by-side versions); only
        // same-folder duplicates (case variants) are skipped.
        var seenNamesByFolder = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        var contextsByFolder = new Dictionary<string, PluginLoadContext>(StringComparer.OrdinalIgnoreCase);

        foreach (var (entryPath, moduleVersionId) in PluginEntryScanner.FindEntryAssemblies(
                     directory, resolver, cancellationToken))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var folder = Path.GetDirectoryName(entryPath) ?? directory;
            if (!seenNamesByFolder.TryGetValue(folder, out var seenNames))
            {
                seenNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                seenNamesByFolder.Add(folder, seenNames);
            }

            var assemblyName = Path.GetFileNameWithoutExtension(entryPath);
            if (!seenNames.Add(assemblyName))
            {
                continue;
            }

            // Reuse a host-loaded copy of this exact build so test seams keep the same static state.
            // A different build with the same assembly name still needs its own context.
            var alreadyLoaded = AssemblyLoadContext.Default.Assemblies.FirstOrDefault(assembly =>
                string.Equals(assembly.GetName().Name, assemblyName, StringComparison.OrdinalIgnoreCase) &&
                assembly.ManifestModule.ModuleVersionId == moduleVersionId);
            // The host carries GenDesc's compile-time dependency, but an installed version can
            // differ. Bind GenDesc in its plugin context so it sees the installed provider.
            if (alreadyLoaded is not null && !string.Equals(
                    assemblyName, "SkyCD.Plugin.Feature.GenDesc", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(assemblyName, "SkyCD.Plugin.Feature.Translation", StringComparison.OrdinalIgnoreCase))
            {
                assemblies.Add(alreadyLoaded);
                RegisterInstalledPlugin(alreadyLoaded);
                continue;
            }

            if (!contextsByFolder.TryGetValue(folder, out var context))
            {
                context = new PluginLoadContext(folder, id =>
                    installedPlugins.TryGetValue(id, out var reference) && reference.TryGetTarget(out var plugin)
                        ? plugin : null);
                contextsByFolder.Add(folder, context);
                contexts.Add(context);
            }

            try
            {
                var assembly = context.LoadEntry(entryPath);
                assemblies.Add(assembly);
                RegisterInstalledPlugin(assembly);
            }
            catch (Exception exception)
            {
                logger.LogWarning(exception, "Skipped '{AssemblyPath}' while scanning plugin assemblies.",
                    entryPath);
            }
        }

        void RegisterInstalledPlugin(Assembly assembly)
        {
            if (DiscoveredPluginFactory.ResolvePluginId(assembly) is { } id)
            {
                // A context can outlive a discovery pass. Keep unrelated collectible assemblies unloadable.
                installedPlugins.TryAdd(id, new WeakReference<Assembly>(assembly));
            }
        }
    }

    private static PathAssemblyResolver CreateMetadataResolver(string directory, CancellationToken cancellationToken)
    {
        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") is string trustedAssemblies)
        {
            foreach (var candidate in trustedAssemblies.Split(Path.PathSeparator))
            {
                AddIfFile(paths, candidate);
            }
        }

        AddIfFile(paths, typeof(object).Assembly.Location);
        AddIfFile(paths, typeof(IPluginCapability).Assembly.Location);
        // Nested plugin folders carry their own references. MetadataLoadContext only resolves
        // paths listed here, so a top-level-only set hides every capability below the root.
        foreach (var candidate in PluginEntryScanner.EnumerateDiscoverableDllFiles(directory, cancellationToken))
        {
            if (!PluginLoadContext.IsSharedHostAssembly(Path.GetFileNameWithoutExtension(candidate)))
            {
                AddIfFile(paths, Path.GetFullPath(candidate));
            }
        }

        return new PathAssemblyResolver(paths);
    }

    private static void AddIfFile(HashSet<string> paths, string? candidate)
    {
        if (!string.IsNullOrWhiteSpace(candidate))
        {
            try
            {
                paths.Add(Path.GetFullPath(candidate));
            }
            catch (Exception)
            {
            }
        }
    }
}
