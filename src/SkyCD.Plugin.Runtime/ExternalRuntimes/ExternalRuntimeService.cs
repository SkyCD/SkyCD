using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Plugin.Runtime.ExternalRuntimes.Exceptions;
using SkyCD.SDK.Services;
using SkyCD.Database.CouchbaseLite.Repository;
using SkyCD.Plugin.Runtime.Documents;

namespace SkyCD.Plugin.Runtime.ExternalRuntimes;

public sealed class ExternalRuntimeService : IRuntimeManager
{
    private static readonly HttpClient Http = new() { MaxResponseContentBufferSize = 8 * 1024 * 1024 };
    private static readonly string DefaultRoot = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SkyCD", "runtimes");

    private readonly string root;
    private readonly RuntimeDownloads downloads;
    private readonly IRepository<RuntimeUsageDocument>? usageRepository;
    private readonly Func<IEnumerable<string>> systemDirectories;
    private readonly bool useStandardLocations;
    private readonly Func<string, bool> isNativeExecutable;
    private readonly SemaphoreSlim operations = new(1);

    static ExternalRuntimeService() => Http.DefaultRequestHeaders.UserAgent.ParseAdd("SkyCD");

    public static ExternalRuntimeService Instance { get; } = new(DefaultRoot, Http);

    public ExternalRuntimeService(IRepository<RuntimeUsageDocument> usageRepository)
        : this(DefaultRoot, Http, usageRepository)
    {
    }

    internal ExternalRuntimeService(string root, HttpClient http,
        IRepository<RuntimeUsageDocument>? usageRepository = null, Func<IEnumerable<string>>? systemDirectories = null,
        Func<string, bool>? isNativeExecutable = null)
    {
        this.root = Path.GetFullPath(root);
        downloads = new RuntimeDownloads(http);
        this.usageRepository = usageRepository;
        useStandardLocations = systemDirectories is null;
        this.isNativeExecutable = isNativeExecutable ?? RuntimeExecutableSearch.IsNativeExecutable;
        this.systemDirectories = systemDirectories ?? (() =>
            (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator));
    }

    private readonly object serviceGate = new();
    private readonly Dictionary<RuntimeServiceProcess, string?> runtimeServices = [];
    private bool exiting;

    private sealed record InstalledRuntime(Version Version, string[] Paths, DateTimeOffset Installed);

    public Task<string?> ResolveRuntimePathAsync(RuntimeKind kind, Version? minimumVersion = null,
        CancellationToken cancellationToken = default) =>
        ResolveForPluginAsync(null, kind, minimumVersion, cancellationToken);

    public async Task<string?> ResolveManagerPathAsync(RuntimeKind kind, string runtimePath,
        CancellationToken cancellationToken = default) =>
        (await ResolveManagerLaunchAsync(kind, runtimePath, cancellationToken))?.ExecutablePath;

    public async Task<IReadOnlyList<string>?> ResolveManagerArgsAsync(RuntimeKind kind, string runtimePath,
        CancellationToken cancellationToken = default) =>
        (await ResolveManagerLaunchAsync(kind, runtimePath, cancellationToken))?.PrefixArguments;

    public async Task<RuntimeManagerLaunch?> ResolveManagerLaunchAsync(RuntimeKind kind, string runtimePath,
        CancellationToken cancellationToken = default)
    {
        var installation = await FindInstallationAsync(kind, runtimePath, cancellationToken);
        if (installation is null) return null;

        if (kind == RuntimeKind.NodeJs)
            return new RuntimeManagerLaunch(installation.ExecutablePath, [installation.PackageManagerPath],
                RuntimeEnvironment(kind, installation.ExecutablePath));

        return new RuntimeManagerLaunch(installation.PackageManagerPath, ["--no-config"],
            new Dictionary<string, string?>
            {
                ["UV_PYTHON"] = installation.ExecutablePath,
                ["UV_PYTHON_DOWNLOADS"] = "never",
                ["UV_PYTHON_INSTALL_BIN"] = "false",
                ["UV_PYTHON_NO_REGISTRY"] = "true",
                ["UV_MANAGED_PYTHON"] = null,
                ["UV_NO_MANAGED_PYTHON"] = null,
                ["UV_CACHE_DIR"] = Path.Combine(KindRoot(kind), ".cache")
            });
    }

    public async Task<int?> RunRuntimeAsync(RuntimeKind kind, string runtimePath, IReadOnlyList<string> arguments,
        string workingDirectory, IReadOnlyDictionary<string, string?>? environment = null,
        CancellationToken cancellationToken = default)
    {
        var installation = await FindInstallationAsync(kind, runtimePath, cancellationToken);
        return installation is null ? null : await RuntimeProcess.RunLaunchAsync(installation.ExecutablePath, arguments,
            workingDirectory, RuntimeEnvironment(kind, installation.ExecutablePath), environment, cancellationToken);
    }

    public Task<IRuntimeServiceHandle?> StartRuntimeServiceAsync(RuntimeKind kind, string runtimePath,
        IReadOnlyList<string> arguments, string workingDirectory, IReadOnlyDictionary<string, string?>? environment = null,
        CancellationToken cancellationToken = default) =>
        StartServiceForPluginAsync(null, kind, runtimePath, arguments, workingDirectory, environment, cancellationToken);

    private Task<IRuntimeServiceHandle?> StartServiceForPluginAsync(string? pluginId, RuntimeKind kind,
        string runtimePath, IReadOnlyList<string> arguments, string workingDirectory,
        IReadOnlyDictionary<string, string?>? environment, CancellationToken cancellationToken) =>
        WithLockAsync<IRuntimeServiceHandle?>(async () =>
        {
            var installation = await FindInstallationCoreAsync(kind, runtimePath, cancellationToken);
            if (installation is null) return null;

            var start = RuntimeProcess.CreateLaunch(installation.ExecutablePath, arguments, workingDirectory,
                RuntimeEnvironment(kind, installation.ExecutablePath), environment);
            lock (serviceGate)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (exiting || RuntimeProcess.TryStart(start) is not { } process) return null;

                var service = new RuntimeServiceProcess(process, start);
                if (runtimeServices.Count == 0) AppDomain.CurrentDomain.ProcessExit += StopServicesOnExit;
                runtimeServices.Add(service, pluginId);
                _ = service.Completion.ContinueWith(_ => ForgetService(service), CancellationToken.None,
                    TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
                return service;
            }
        }, cancellationToken);

    private void ForgetService(RuntimeServiceProcess service)
    {
        lock (serviceGate)
        {
            runtimeServices.Remove(service);
            if (runtimeServices.Count == 0) AppDomain.CurrentDomain.ProcessExit -= StopServicesOnExit;
        }
    }

    private void StopServicesOnExit(object? sender, EventArgs args)
    {
        RuntimeServiceProcess[] services;
        lock (serviceGate)
        {
            exiting = true;
            services = runtimeServices.Keys.ToArray();
        }

        Task.WhenAll(services.Select(service => service.DisposeAsync().AsTask())).GetAwaiter().GetResult();
    }

    private static IReadOnlyDictionary<string, string?> RuntimeEnvironment(RuntimeKind kind, string executable)
    {
        var directory = Path.GetDirectoryName(executable)!;
        var searchPath = Environment.GetEnvironmentVariable("PATH");
        var environment = new Dictionary<string, string?>
        {
            ["PATH"] = string.IsNullOrEmpty(searchPath) ? directory : directory + Path.PathSeparator + searchPath
        };
        if (kind == RuntimeKind.NodeJs)
        {
            environment["NODE_OPTIONS"] = null;
            environment["NODE_PATH"] = null;
        }
        else
        {
            environment["PYTHONHOME"] = null;
            environment["PYTHONPATH"] = null;
        }

        return environment;
    }

    public async Task<int?> RunManagerAsync(RuntimeKind kind, string runtimePath, IReadOnlyList<string> arguments,
        string workingDirectory, IReadOnlyDictionary<string, string?>? environment = null,
        CancellationToken cancellationToken = default)
    {
        var launch = await ResolveManagerLaunchAsync(kind, runtimePath, cancellationToken);
        return launch is null ? null : await RuntimeProcess.RunLaunchAsync(launch.ExecutablePath, launch.PrefixArguments.Concat(arguments),
            workingDirectory, launch.Environment, environment, cancellationToken);
    }

    private Task<RuntimeInstallation?> FindInstallationAsync(RuntimeKind kind, string runtimePath,
        CancellationToken cancellationToken) =>
        WithLockAsync(() => FindInstallationCoreAsync(kind, runtimePath, cancellationToken), cancellationToken);

    private async Task<RuntimeInstallation?> FindInstallationCoreAsync(RuntimeKind kind, string runtimePath,
        CancellationToken cancellationToken)
    {
        if (!Path.IsPathFullyQualified(runtimePath)) return null;
        var local = ReadManaged(kind).FirstOrDefault(item => SystemPathComparer.Equals(item.ExecutablePath, runtimePath));
        if (local is not null) return local;
        await foreach (var system in FindSystemInstallationsAsync(kind,
                           version => kind != RuntimeKind.Python || version.Major >= 3, cancellationToken))
        {
            if (SameSystemPath(system.ExecutablePath, runtimePath)) return system;
        }

        return null;
    }

    public IRuntimeManager ForPlugin(string pluginId) => new PluginRuntimeService(this, pluginId);

    private sealed class PluginRuntimeService(ExternalRuntimeService service, string pluginId) : IRuntimeManager
    {
        public Task<string?> ResolveRuntimePathAsync(RuntimeKind kind, Version? minimumVersion = null,
            CancellationToken cancellationToken = default) =>
            service.ResolveForPluginAsync(pluginId, kind, minimumVersion, cancellationToken);

        public Task<string?> ResolveManagerPathAsync(RuntimeKind kind, string runtimePath,
            CancellationToken cancellationToken = default) =>
            service.ResolveManagerPathAsync(kind, runtimePath, cancellationToken);

        public Task<IReadOnlyList<string>?> ResolveManagerArgsAsync(RuntimeKind kind, string runtimePath,
            CancellationToken cancellationToken = default) =>
            service.ResolveManagerArgsAsync(kind, runtimePath, cancellationToken);

        public Task<RuntimeManagerLaunch?> ResolveManagerLaunchAsync(RuntimeKind kind, string runtimePath,
            CancellationToken cancellationToken = default) =>
            service.ResolveManagerLaunchAsync(kind, runtimePath, cancellationToken);

        public Task<int?> RunRuntimeAsync(RuntimeKind kind, string runtimePath, IReadOnlyList<string> arguments,
            string workingDirectory, IReadOnlyDictionary<string, string?>? environment = null,
            CancellationToken cancellationToken = default) =>
            service.RunRuntimeAsync(kind, runtimePath, arguments, workingDirectory, environment, cancellationToken);

        public Task<IRuntimeServiceHandle?> StartRuntimeServiceAsync(RuntimeKind kind, string runtimePath,
            IReadOnlyList<string> arguments, string workingDirectory, IReadOnlyDictionary<string, string?>? environment = null,
            CancellationToken cancellationToken = default) =>
            service.StartServiceForPluginAsync(pluginId, kind, runtimePath, arguments, workingDirectory, environment, cancellationToken);

        public Task<int?> RunManagerAsync(RuntimeKind kind, string runtimePath, IReadOnlyList<string> arguments,
            string workingDirectory, IReadOnlyDictionary<string, string?>? environment = null,
            CancellationToken cancellationToken = default) =>
            service.RunManagerAsync(kind, runtimePath, arguments, workingDirectory, environment, cancellationToken);
    }

    private Task<string?> ResolveForPluginAsync(string? pluginId, RuntimeKind kind, Version? minimum,
        CancellationToken cancellationToken) => WithLockAsync<string?>(async () =>
    {
        RuntimeInstallation installation;
        try { installation = await ResolveCoreAsync(kind, minimum, cancellationToken); }
        catch (RuntimeVersionTooOldException) { return null; }

        if (pluginId is not null)
        {
            var usage = GetUsage(kind);
            if (!usage.PluginIds.Contains(pluginId, StringComparer.OrdinalIgnoreCase))
            {
                usage.PluginIds = [.. usage.PluginIds, pluginId];
                usage.CleanupPending = false;
                SaveUsage(usage);
            }
        }

        return installation.ExecutablePath;
    }, cancellationToken);

    private async Task<RuntimeInstallation> ResolveCoreAsync(RuntimeKind kind, Version? minimum,
        CancellationToken cancellationToken)
    {
        if (kind == RuntimeKind.Python && (minimum is null || minimum.Major < 3))
            minimum = new Version(3, 0);

        bool Matches(Version version) => MeetsMinimum(version, minimum);
        var usage = GetUsage(kind);
        var local = ReadManaged(kind).FirstOrDefault();
        if (local is not null && usage.PreferLocal)
        {
            EnsureMinimum(kind, local.Version, minimum);
            return local;
        }

        RuntimeInstallation? latestSystem = null;
        await foreach (var system in FindSystemInstallationsAsync(kind,
                           version => kind != RuntimeKind.Python || version.Major >= 3, cancellationToken))
        {
            if (!usage.PreferLocal && usage.PreferredSystemPath is { } path && SameSystemPath(system.ExecutablePath, path))
            {
                EnsureMinimum(kind, system.Version, minimum);
                return system;
            }

            if (Matches(system.Version) && (latestSystem is null || system.Version > latestSystem.Version))
                latestSystem = system;
        }

        return latestSystem ?? (local is not null && Matches(local.Version) ? local : null)
            ?? await InstallAsync(kind, minimum, cancellationToken);
    }

    public async Task<RuntimeStatus> InspectAsync(RuntimeKind kind, CancellationToken cancellationToken)
    {
        var local = ReadManaged(kind).FirstOrDefault();
        var systems = new List<RuntimeSystemInstallation>();
        await foreach (var system in FindSystemInstallationsAsync(kind,
                           version => kind != RuntimeKind.Python || version.Major >= 3, cancellationToken))
        {
            systems.Add(new RuntimeSystemInstallation(system, await ProbeManagerAsync(kind, system, cancellationToken)));
        }

        var usage = GetUsage(kind);
        var preferred = usage.PreferredSystemPath is { } path
            ? systems.FirstOrDefault(system => SameSystemPath(system.Installation.ExecutablePath, path)) : null;
        var active = preferred ?? systems.MaxBy(system => system.Installation.Version);
        return new RuntimeStatus(local, systems, active?.Installation.ExecutablePath, usage.PreferLocal,
            await ProbeManagerAsync(kind, local, cancellationToken), usage.PluginIds);
    }

    public Task SetPreferredSystemAsync(RuntimeKind kind, string executablePath, CancellationToken cancellationToken) =>
        WithLockAsync(async () =>
        {
            await foreach (var system in FindSystemInstallationsAsync(kind,
                               version => kind != RuntimeKind.Python || version.Major >= 3, cancellationToken))
            {
                if (!SameSystemPath(system.ExecutablePath, executablePath)) continue;
                var usage = GetUsage(kind);
                usage.PreferLocal = false;
                usage.PreferredSystemPath = system.ExecutablePath;
                SaveUsage(usage);
                return true;
            }

            throw new RuntimeUnavailableException(kind);
        }, cancellationToken);

    public Task InstallOrUpdateAsync(RuntimeKind kind, CancellationToken cancellationToken) =>
        WithLockAsync(async () =>
        {
            var alreadyInstalled = ReadManaged(kind).Any();
            await InstallAsync(kind, null, cancellationToken);
            var usage = GetUsage(kind);
            if (!alreadyInstalled) usage.ManuallyInstalled = true;
            usage.CleanupPending = false;
            SaveUsage(usage);
            return true;
        }, cancellationToken);

    public Task SetPreferredSourceAsync(RuntimeKind kind, bool preferLocal, CancellationToken cancellationToken) =>
        WithLockAsync(async () =>
        {
            var usage = GetUsage(kind);
            if (preferLocal && !ReadManaged(kind).Any())
            {
                await InstallAsync(kind, null, cancellationToken);
                usage.ManuallyInstalled = true;
                usage.CleanupPending = false;
            }

            usage.PreferLocal = preferLocal;
            SaveUsage(usage);
            return true;
        }, cancellationToken);

    public Task RemoveAsync(RuntimeKind kind, CancellationToken cancellationToken) =>
        WithLockAsync(() =>
        {
            var usage = GetUsage(kind);
            if (usage.PluginIds.Length > 0) throw new RuntimeInUseException(kind);
            DeleteLocal(kind);
            usage.ManuallyInstalled = false;
            usage.CleanupPending = false;
            usage.PreferLocal = false;
            SaveUsage(usage);
            return Task.FromResult(true);
        }, cancellationToken);

    public Task<T> ActivatePluginAsync<T>(string pluginId, IReadOnlyList<RuntimeRequirement> requirements,
        Func<T> activate, Func<T, bool> succeeded, CancellationToken cancellationToken) =>
        WithLockAsync(async () =>
        {
            var added = new HashSet<RuntimeKind>();
            var success = false;
            try
            {
                foreach (var requirement in requirements)
                {
                    var usage = GetUsage(requirement.Kind);
                    var alreadyOwned = usage.PluginIds.Contains(pluginId, StringComparer.OrdinalIgnoreCase);
                    if (!alreadyOwned)
                    {
                        added.Add(requirement.Kind);
                        usage.PluginIds = [.. usage.PluginIds, pluginId];
                        usage.CleanupPending = false;
                        SaveUsage(usage);
                    }

                    await ResolveCoreAsync(requirement.Kind, requirement.Minimum,
                        cancellationToken);
                }

                cancellationToken.ThrowIfCancellationRequested();
                var result = activate();
                success = succeeded(result);
                return result;
            }
            finally
            {
                if (!success)
                {
                    foreach (var kind in added) MarkReleased(kind, pluginId);
                    if (added.Count > 0)
                    {
                        try { PruneUnused(); }
                        catch (IOException) { }
                        catch (UnauthorizedAccessException) { }
                    }
                }
            }
        }, cancellationToken);

    public Task ReleasePluginAsync(string pluginId) =>
        WithLockAsync(async () =>
        {
            RuntimeServiceProcess[] services;
            lock (serviceGate)
            {
                services = runtimeServices.Where(pair => string.Equals(pair.Value, pluginId, StringComparison.OrdinalIgnoreCase))
                    .Select(pair => pair.Key).ToArray();
            }

            await Task.WhenAll(services.Select(service => service.DisposeAsync().AsTask()));
            foreach (var kind in Enum.GetValues<RuntimeKind>()) MarkReleased(kind, pluginId);
            PruneUnused();
            return true;
        }, CancellationToken.None);

    private void MarkReleased(RuntimeKind kind, string pluginId)
    {
        var usage = GetUsage(kind);
        var remaining = usage.PluginIds.Where(id => !string.Equals(id, pluginId, StringComparison.OrdinalIgnoreCase))
            .ToArray();
        if (remaining.Length != usage.PluginIds.Length)
        {
            usage.PluginIds = remaining;
            usage.CleanupPending = remaining.Length == 0 && !usage.ManuallyInstalled;
            SaveUsage(usage);
        }
    }

    public Task RetryCleanupAsync(CancellationToken cancellationToken) => WithLockAsync(() =>
    {
        PruneUnused();
        return Task.FromResult(true);
    }, cancellationToken);

    private void PruneUnused()
    {
        Exception? failure = null;
        foreach (var kind in Enum.GetValues<RuntimeKind>())
        {
            try { PruneIfUnused(kind, GetUsage(kind)); }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                failure ??= exception;
            }
        }
        if (failure is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(failure);
    }

    private void PruneIfUnused(RuntimeKind kind, RuntimeUsageDocument usage)
    {
        if (!usage.CleanupPending || usage.ManuallyInstalled || usage.PluginIds.Length > 0) return;
        DeleteLocal(kind);
        usage.PreferLocal = false;
        usage.CleanupPending = false;
        SaveUsage(usage);
    }

    private void DeleteLocal(RuntimeKind kind)
    {
        var directory = KindRoot(kind);
        if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
    }

    private RuntimeUsageDocument GetUsage(RuntimeKind kind)
    {
        var id = kind.ToString();
        return usageRepository?.Get(id) ?? new RuntimeUsageDocument { Id = id };
    }

    private void SaveUsage(RuntimeUsageDocument usage) => usageRepository?.Save(usage.Id, usage);

    private async Task<T> WithLockAsync<T>(Func<Task<T>> action, CancellationToken cancellationToken)
    {
        await operations.WaitAsync(cancellationToken);
        try
        {
            using var lease = await LockInstallationAsync(cancellationToken);
            return await action();
        }
        finally
        {
            operations.Release();
        }
    }

    private static Task<Version?> ProbeManagerAsync(RuntimeKind kind, RuntimeInstallation? installation,
        CancellationToken cancellationToken) => installation is null
        ? Task.FromResult<Version?>(null)
        : kind == RuntimeKind.NodeJs
            ? Task.FromResult(NpmInstallation.ReadVersion(installation.PackageManagerPath))
            : ProbeUvAsync(installation.PackageManagerPath, cancellationToken);

    private async Task<FileStream> LockInstallationAsync(CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(root);
        var lockPath = Path.Combine(root, ".lock");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromMinutes(5));
        while (true)
        {
            timeout.Token.ThrowIfCancellationRequested();
            try
            {
                return new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            catch (IOException exception) when ((exception.HResult & 0xFFFF) is 11 or 32 or 33 or 35)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(150), timeout.Token);
            }
        }
    }

    private async Task<RuntimeInstallation> InstallAsync(RuntimeKind kind, Version? minimum,
        CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromMinutes(5));
        var previous = ReadManaged(kind).FirstOrDefault(item => MeetsMinimum(item.Version, minimum));
        var directory = Directory.CreateDirectory(Path.Combine(KindRoot(kind), Guid.NewGuid().ToString("N"))).FullName;
        try
        {
            var paths = kind == RuntimeKind.NodeJs
                ? await downloads.InstallNodeAsync(directory, version => MeetsMinimum(version, minimum),
                    previous?.Version, timeout.Token)
                : await downloads.InstallPythonAsync(directory, minimum, timeout.Token);
            if (paths is null && previous is not null)
            {
                Directory.Delete(directory, recursive: true);
                return previous;
            }
            if (paths is null) throw new RuntimeUnavailableException(kind);

            var executable = ResolveChild(directory, paths[0]);
            var manager = ResolveChild(directory, paths[1]);
            if (executable is null || manager is null ||
                await ProbeRuntimeAsync(kind, executable, timeout.Token) is not { } found)
                throw new RuntimeUnavailableException(kind);
            EnsureMinimum(kind, found, minimum);

            if (previous is not null && (previous.Version > found || previous.Version == found &&
                await ProbeUvAsync(manager, timeout.Token) <= await ProbeUvAsync(previous.PackageManagerPath, timeout.Token)))
            {
                Directory.Delete(directory, recursive: true);
                return previous;
            }

            var manifest = new InstalledRuntime(found, paths, DateTimeOffset.UtcNow);
            var staging = Path.Combine(directory, "runtime.pending");
            await File.WriteAllTextAsync(staging, JsonSerializer.Serialize(manifest), timeout.Token);
            File.Move(staging, Path.Combine(directory, "runtime.json"));
            return new RuntimeInstallation(executable, found, manager);
        }
        catch
        {
            try { Directory.Delete(directory, recursive: true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            throw;
        }
    }

    private string KindRoot(RuntimeKind kind) => Path.Combine(root, kind switch
    {
        RuntimeKind.NodeJs => "node",
        RuntimeKind.Python => "python",
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    });

    private IEnumerable<RuntimeInstallation> ReadManaged(RuntimeKind kind)
    {
        var directory = KindRoot(kind);
        if (!Directory.Exists(directory)) return [];

        return Directory.EnumerateDirectories(directory)
            .Select(path => (Path: path, Manifest: ReadManifest(path)))
            .Where(item => item.Manifest is not null)
            .OrderByDescending(item => item.Manifest!.Version)
            .ThenByDescending(item => item.Manifest!.Installed)
            .Select(item => ReadInstallation(item.Path, item.Manifest!))
            .OfType<RuntimeInstallation>();
    }

    private static InstalledRuntime? ReadManifest(string directory)
    {
        var path = Path.Combine(directory, "runtime.json");
        try
        {
            return File.Exists(path) ? JsonSerializer.Deserialize<InstalledRuntime>(File.ReadAllText(path)) : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static RuntimeInstallation? ReadInstallation(string directory, InstalledRuntime manifest) =>
        manifest.Paths is [var executablePath, var managerPath] && manifest.Version is not null &&
        ResolveChild(directory, executablePath) is { } executable && ResolveChild(directory, managerPath) is { } manager
            ? new RuntimeInstallation(executable, manifest.Version, manager)
            : null;

    private static string? ResolveChild(string directory, string relative)
    {
        if (string.IsNullOrWhiteSpace(relative) || Path.IsPathRooted(relative)) return null;
        var path = Path.GetFullPath(relative, directory);
        return path.StartsWith(directory + Path.DirectorySeparatorChar, StringComparison.Ordinal) && File.Exists(path)
            ? path
            : null;
    }

    private async IAsyncEnumerable<RuntimeInstallation> FindSystemInstallationsAsync(RuntimeKind kind, Func<Version, bool> matches,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var directories = systemDirectories().Where(Path.IsPathFullyQualified).Distinct(
            OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal).ToArray();
        var names = kind == RuntimeKind.NodeJs ? new[] { "node" } : ["python3", "python"];
        var uv = kind == RuntimeKind.Python ? await FindSystemUvAsync(directories, cancellationToken) : null;
        if (kind == RuntimeKind.Python && uv is null) yield break;
        var seen = new HashSet<string>(SystemPathComparer);
        await foreach (var executable in FindRuntimePathsAsync(kind, names, directories, cancellationToken))
        {
            var identity = SystemIdentity(executable);
            if (seen.Contains(identity) || !isNativeExecutable(executable)) continue;
            var manager = uv ?? NpmInstallation.FindCli(Path.GetDirectoryName(executable)!);
            if (manager is null ||
                await ProbeRuntimeAsync(kind, executable, cancellationToken) is not { } version || !matches(version))
                continue;

            seen.Add(identity);
            yield return new RuntimeInstallation(executable, version, manager);
        }
    }

    private async IAsyncEnumerable<string> FindRuntimePathsAsync(RuntimeKind kind, string[] names, string[] directories,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        foreach (var name in names)
        {
            await foreach (var path in RuntimeExecutableSearch.FindAsync(name, directories, useStandardLocations,
                               cancellationToken))
                yield return path;
        }

        if (kind != RuntimeKind.Python) yield break;
        foreach (var path in RuntimeExecutableSearch.FindVersionedPython(directories, useStandardLocations))
        {
            cancellationToken.ThrowIfCancellationRequested();
            yield return path;
        }
    }

    private static StringComparer SystemPathComparer =>
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    private static bool SameSystemPath(string first, string second) =>
        SystemPathComparer.Equals(SystemIdentity(first), SystemIdentity(second));

    private static string SystemIdentity(string path)
    {
        try
        {
            var directory = new DirectoryInfo(Path.GetDirectoryName(path)!);
            if (directory.ResolveLinkTarget(true) is { } target)
                path = Path.Combine(target.FullName, Path.GetFileName(path));

            // Virtual environments can share the same Python executable and still have different libraries.
            if (Path.GetDirectoryName(path) is { } bin &&
                (File.Exists(Path.Combine(bin, "pyvenv.cfg")) || File.Exists(Path.Combine(bin, "..", "pyvenv.cfg"))))
                return path;

            return File.ResolveLinkTarget(path, true)?.FullName ?? path;
        }
        catch (IOException) { return path; }
        catch (UnauthorizedAccessException) { return path; }
    }

    private async Task<string?> FindSystemUvAsync(string[] directories, CancellationToken cancellationToken)
    {
        await foreach (var executable in RuntimeExecutableSearch.FindAsync("uv", directories, useStandardLocations,
                           cancellationToken))
        {
            if (isNativeExecutable(executable) && await ProbeUvAsync(executable, cancellationToken) is not null)
                return executable;
        }

        return null;
    }

    private static Task<Version?> ProbeRuntimeAsync(RuntimeKind kind, string path, CancellationToken cancellationToken) =>
        kind == RuntimeKind.NodeJs
            ? ProbeVersionAsync(path, ["-p", "process.release.name + ':' + process.versions.node"], "node:", cancellationToken)
            : ProbeVersionAsync(path, ["-I", "-S", "-c",
                "import sys; v=sys.version_info; print('python:%d.%d.%d' % v[:3] if v.releaselevel == 'final' else '')"],
                "python:", cancellationToken);

    private static Task<Version?> ProbeUvAsync(string path, CancellationToken cancellationToken) =>
        ProbeVersionAsync(path, ["--version"], "uv ", cancellationToken);

    private static async Task<Version?> ProbeVersionAsync(string path, string[] arguments, string prefix,
        CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(3));
        try
        {
            var output = await RuntimeProcess.RunAsync(path, arguments, timeout.Token, cleanRuntimeEnvironment: true);
            return output?.StartsWith(prefix, StringComparison.Ordinal) == true &&
                Version.TryParse(output[prefix.Length..].Split(' ', 2)[0], out var version) ? version : null;
        }
        catch (Win32Exception) { return null; }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested) { return null; }
    }

    private static void EnsureMinimum(RuntimeKind kind, Version found, Version? minimum)
    {
        if (minimum is not null && found < Normalize(minimum))
            throw new RuntimeVersionTooOldException(kind, found, minimum);
    }

    // A major/minor request is equivalent to that release with a zero patch.
    private static bool MeetsMinimum(Version version, Version? minimum) =>
        minimum is null || version >= Normalize(minimum);

    private static Version Normalize(Version version) => version.Build < 0
        ? new Version(version.Major, version.Minor, 0)
        : version;
}
