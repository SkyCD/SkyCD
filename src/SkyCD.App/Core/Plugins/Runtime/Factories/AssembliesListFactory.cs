using NuGet.Versioning;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Runtime.Loader;
using System.Threading;
using Microsoft.Extensions.Logging;
using SkyCD.Plugin.Runtime.Hosting;
using SkyCD.Plugin.Runtime.Discovery;
using SkyCD.Runtime.PluginMarketplace.Loading;
using SkyCD.SDK.Attributes;
using SkyCD.SDK.Plugins;

namespace SkyCD.Plugin.Runtime.Factories;

public sealed class AssembliesListFactory(ILogger<AssembliesListFactory> logger)
{
    /// <summary>Contexts created by the last <see cref="BuildFromPaths"/> call, one per plugin folder.</summary>
    public IReadOnlyCollection<PluginLoadContext> LoadedContexts { get; private set; } = [];

    public IReadOnlyCollection<Assembly> BuildFromPaths(
        IEnumerable<string> directories,
        CancellationToken cancellationToken = default, NuGetVersion? hostVersion = null)
    {
        var assemblies = new List<Assembly>();
        var contexts = new List<PluginLoadContext>();

        var roots = directories.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        foreach (var directory in roots)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!Directory.Exists(directory))
            {
                logger.LogWarning("Plugin directory not found: {Directory}", directory);
                continue;
            }

            try
            {
                var resolver = CreateMetadataResolver(directory, roots, cancellationToken);
                foreach (var unreadable in PluginEntryScanner.FindUnreadableAssemblyPaths(directory,
                             PluginRuntimeProfile.Options, cancellationToken))
                {
                    logger.LogWarning("Skipped '{AssemblyPath}' while scanning plugin assemblies.",
                        unreadable);
                }

                BuildFromDirectory(directory, resolver, assemblies, contexts, cancellationToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                logger.LogWarning(exception, "Skipped plugin directory '{Directory}' while scanning assemblies.",
                    directory);
            }
        }

        // Bind before runtime discovery inspects any consumer types. The provider remains in its own
        // collectible context, so both sides use the same type identity.
        BindDependencyAssemblies(assemblies, contexts, hostVersion, cancellationToken);
        LoadedContexts = contexts;
        return assemblies;
    }

    private void BindDependencyAssemblies(IReadOnlyCollection<Assembly> assemblies,
        IReadOnlyCollection<PluginLoadContext> contexts, NuGetVersion? hostVersion, CancellationToken cancellationToken)
    {
        var providers = new Dictionary<string, Assembly>(StringComparer.OrdinalIgnoreCase);
        var dependencyIds = new Dictionary<PluginLoadContext, HashSet<string>>();
        foreach (var assembly in assemblies)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var id = assembly.GetCustomAttribute<PluginIdAttribute>()?.Id ?? assembly.GetName().Name;
                if (id is not null && (hostVersion is null || PluginCompatibilityEvaluator.IsCompatibleWithBounds(
                        hostVersion, assembly.GetCustomAttribute<MinHostVersionAttribute>()?.Version,
                        assembly.GetCustomAttribute<MaxHostVersionAttribute>()?.Version)))
                {
                    providers.TryAdd(id, assembly);
                }

                if (AssemblyLoadContext.GetLoadContext(assembly) is PluginLoadContext context &&
                    contexts.Contains(context))
                {
                    if (!dependencyIds.TryGetValue(context, out var ids))
                    {
                        ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                        dependencyIds.Add(context, ids);
                    }

                    ids.UnionWith(assembly.GetCustomAttributes<RequiredPluginAttribute>()
                        .Select(attribute => attribute.PluginId));
                }
            }
            catch (Exception exception)
            {
                logger.LogWarning(exception, "Could not inspect dependency assemblies for plugin '{AssemblyName}'.",
                    assembly.FullName);
            }
        }

        foreach (var (context, ids) in dependencyIds)
        {
            var dependencies = ids.Select(id => providers.GetValueOrDefault(id)).OfType<Assembly>().ToArray();
            if (dependencies.Length > 0)
            {
                context.Resolving += (_, requested) => dependencies.FirstOrDefault(dependency =>
                    AssemblyName.ReferenceMatchesDefinition(requested, dependency.GetName()) &&
                    dependency.GetName().Version >= requested.Version);
            }
        }
    }

    private void BuildFromDirectory(
        string directory,
        PathAssemblyResolver resolver,
        List<Assembly> assemblies,
        List<PluginLoadContext> contexts,
        CancellationToken cancellationToken)
    {
        // Same-named entries in DIFFERENT folders must all load (side-by-side versions); only
        // same-folder duplicates (case variants) are skipped.
        var seenNamesByFolder = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        var contextsByFolder = new Dictionary<string, PluginLoadContext>(StringComparer.OrdinalIgnoreCase);

        foreach (var entryPath in PluginEntryScanner.FindEntryAssemblyPaths(directory, resolver,
                     PluginRuntimeProfile.Options, cancellationToken))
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

            var (identityName, moduleVersionId) = ReadAssemblyIdentity(entryPath);
            // The runtime contains built-in capabilities that are registered by the host.
            if (string.Equals(identityName, typeof(AssembliesListFactory).Assembly.GetName().Name,
                    StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            // Reuse a host-loaded copy of this exact build so test seams keep the same static state.
            // A different build with the same assembly name still needs its own context.
            var alreadyLoaded = AssemblyLoadContext.Default.Assemblies.FirstOrDefault(assembly =>
                string.Equals(assembly.GetName().Name, assemblyName, StringComparison.OrdinalIgnoreCase) &&
                assembly.ManifestModule.ModuleVersionId == moduleVersionId);
            if (alreadyLoaded is not null)
            {
                assemblies.Add(alreadyLoaded);
                continue;
            }

            if (!contextsByFolder.TryGetValue(folder, out var context))
            {
                context = new PluginLoadContext(folder, PluginRuntimeProfile.SharedHostAssemblies);
                contextsByFolder.Add(folder, context);
                contexts.Add(context);
            }

            try
            {
                assemblies.Add(context.LoadEntry(entryPath));
            }
            catch (Exception exception)
            {
                logger.LogWarning(exception, "Skipped '{AssemblyPath}' while scanning plugin assemblies.",
                    entryPath);
            }
        }
    }

    private static (string Name, Guid ModuleVersionId) ReadAssemblyIdentity(string assemblyPath)
    {
        using var stream = new FileStream(assemblyPath, FileMode.Open, FileAccess.Read, FileShare.Read);
        using var peReader = new PEReader(stream);
        var reader = peReader.GetMetadataReader();
        return (reader.GetString(reader.GetAssemblyDefinition().Name), reader.GetGuid(reader.GetModuleDefinition().Mvid));
    }

    private static PathAssemblyResolver CreateMetadataResolver(string directory, IReadOnlyCollection<string> roots,
        CancellationToken cancellationToken)
    {
        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var hostLibraryDirectory = Path.GetDirectoryName(typeof(IPluginCapability).Assembly.Location);
        if (AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") is string trustedAssemblies)
        {
            foreach (var candidate in trustedAssemblies.Split(Path.PathSeparator))
            {
                // The build can move host dependencies beside the SDK while leaving their
                // original paths in the runtime's trusted assembly list.
                AddIfFile(paths, File.Exists(candidate) || hostLibraryDirectory is null
                    ? candidate
                    : Path.Combine(hostLibraryDirectory, Path.GetFileName(candidate)));
            }
        }

        AddIfFile(paths, typeof(object).Assembly.Location);
        AddIfFile(paths, typeof(IPluginCapability).Assembly.Location);
        // Nested plugin folders carry their own references. MetadataLoadContext only resolves
        // paths listed here, so a top-level-only set hides every capability below the root.
        foreach (var root in roots.Prepend(directory).Distinct(StringComparer.OrdinalIgnoreCase).Where(Directory.Exists))
            foreach (var candidate in EnumerateDiscoverableDllFiles(root, cancellationToken))
            {
                if (!PluginLoadContext.IsSharedHostAssembly(Path.GetFileNameWithoutExtension(candidate),
                        PluginRuntimeProfile.SharedHostAssemblies))
                {
                    AddIfFile(paths, Path.GetFullPath(candidate));
                }
            }

        return new PathAssemblyResolver(paths);
    }

    private static IEnumerable<string> EnumerateDiscoverableDllFiles(string directory,
        CancellationToken cancellationToken)
    {
        var pending = new Queue<string>();
        pending.Enqueue(directory);
        while (pending.TryDequeue(out var folder))
        {
            cancellationToken.ThrowIfCancellationRequested();
            foreach (var child in Directory.EnumerateDirectories(folder))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var name = Path.GetFileName(child);
                if (!name.StartsWith(".backup-", StringComparison.OrdinalIgnoreCase) &&
                    !name.StartsWith(".replace-", StringComparison.OrdinalIgnoreCase) &&
                    !name.StartsWith(".uninstall-", StringComparison.OrdinalIgnoreCase))
                {
                    pending.Enqueue(child);
                }
            }

            foreach (var file in Directory.EnumerateFiles(folder, "*.dll"))
            {
                cancellationToken.ThrowIfCancellationRequested();
                yield return file;
            }
        }
    }

    private static void AddIfFile(HashSet<string> paths, string? candidate)
    {
        if (File.Exists(candidate))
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
