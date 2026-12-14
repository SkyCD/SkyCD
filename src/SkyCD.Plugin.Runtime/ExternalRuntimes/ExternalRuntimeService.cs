using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Services;
using SkyCD.Couchbase.Repository;
using SkyCD.Plugin.Runtime.Documents;

namespace SkyCD.Plugin.Runtime.ExternalRuntimes;

public sealed class ExternalRuntimeService : IRuntimeService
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

    private sealed record InstalledRuntime(Version Version, string[] Paths, DateTimeOffset Installed);

    public Task<RuntimeInstallation> ResolveAsync(RuntimeKind kind, Version? minimumVersion = null,
        Version? maximumVersionExclusive = null, CancellationToken cancellationToken = default) =>
        ResolveForPluginAsync(null, kind, minimumVersion, maximumVersionExclusive, cancellationToken);

    public IRuntimeService ForPlugin(string pluginId) => new PluginRuntimeService(this, pluginId);

    private sealed class PluginRuntimeService(ExternalRuntimeService service, string pluginId) : IRuntimeService
    {
        public Task<RuntimeInstallation> ResolveAsync(RuntimeKind kind, Version? minimumVersion = null,
            Version? maximumVersionExclusive = null, CancellationToken cancellationToken = default) =>
            service.ResolveForPluginAsync(pluginId, kind, minimumVersion, maximumVersionExclusive, cancellationToken);
    }

    private Task<RuntimeInstallation> ResolveForPluginAsync(string? pluginId, RuntimeKind kind, Version? minimum,
        Version? maximum, CancellationToken cancellationToken) => WithLockAsync(async () =>
    {
        var installation = await ResolveCoreAsync(kind, minimum, maximum, cancellationToken);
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

        return installation;
    }, cancellationToken);

    private async Task<RuntimeInstallation> ResolveCoreAsync(RuntimeKind kind, Version? minimum, Version? maximum,
        CancellationToken cancellationToken)
    {
        if (kind == RuntimeKind.Python) minimum ??= new Version(3, 0);
        if (minimum is not null && maximum is not null && Normalize(minimum) >= Normalize(maximum))
            throw new ArgumentOutOfRangeException(nameof(maximum));

        bool Matches(Version version) => InRange(version, minimum, maximum);
        var local = ReadManaged(kind).FirstOrDefault(item => Matches(item.Version));
        if (local is not null && GetUsage(kind).PreferLocal) return local;

        return await FindSystemAsync(kind, Matches, cancellationToken) ?? local ??
            await InstallAsync(kind, minimum, maximum, cancellationToken);
    }

    public async Task<RuntimeStatus> InspectAsync(RuntimeKind kind, CancellationToken cancellationToken)
    {
        var local = ReadManaged(kind).FirstOrDefault();
        var system = await FindSystemAsync(kind, version => kind != RuntimeKind.Python || version.Major >= 3, cancellationToken);
        var usage = GetUsage(kind);
        return new RuntimeStatus(local, system, usage.PreferLocal,
            await ProbeManagerAsync(local, cancellationToken), await ProbeManagerAsync(system, cancellationToken),
            usage.PluginIds);
    }

    public Task InstallOrUpdateAsync(RuntimeKind kind, CancellationToken cancellationToken) =>
        WithLockAsync(async () =>
        {
            var alreadyInstalled = ReadManaged(kind).Any();
            await InstallAsync(kind, null, null, cancellationToken);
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
                await InstallAsync(kind, null, null, cancellationToken);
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

                    await ResolveCoreAsync(requirement.Kind, requirement.Minimum, requirement.MaximumExclusive,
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
        WithLockAsync(() =>
        {
            foreach (var kind in Enum.GetValues<RuntimeKind>()) MarkReleased(kind, pluginId);
            PruneUnused();
            return Task.FromResult(true);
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

    private static Task<Version?> ProbeManagerAsync(RuntimeInstallation? installation, CancellationToken cancellationToken) =>
        installation switch
        {
            null => Task.FromResult<Version?>(null),
            { PackageManagerArguments: [var cli] } => Task.FromResult(NpmInstallation.ReadVersion(cli)),
            _ => ProbeUvAsync(installation.PackageManagerPath, cancellationToken)
        };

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

    private async Task<RuntimeInstallation> InstallAsync(RuntimeKind kind, Version? minimum, Version? maximum,
        CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromMinutes(5));
        var previous = ReadManaged(kind).FirstOrDefault(item => InRange(item.Version, minimum, maximum));
        var directory = Directory.CreateDirectory(Path.Combine(KindRoot(kind), Guid.NewGuid().ToString("N"))).FullName;
        try
        {
            var paths = kind == RuntimeKind.NodeJs
                ? await downloads.InstallNodeAsync(directory, version => InRange(version, minimum, maximum),
                    previous?.Version, timeout.Token)
                : await downloads.InstallPythonAsync(directory, minimum, maximum, timeout.Token);
            if (paths is null && previous is not null)
            {
                Directory.Delete(directory, recursive: true);
                return previous;
            }
            if (paths is null) throw new RuntimeUnavailableException(kind);

            var executable = ResolveChild(directory, paths[0]);
            var manager = ResolveChild(directory, paths[1]);
            if (executable is null || manager is null ||
                await ProbeRuntimeAsync(kind, executable, timeout.Token) is not { } found ||
                !InRange(found, minimum, maximum))
                throw new RuntimeUnavailableException(kind);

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
            return CreateInstallation(kind, executable, manager, found);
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
            .OrderByDescending(item => item.Manifest!.Installed)
            .Select(item => ReadInstallation(kind, item.Path, item.Manifest!))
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

    private static RuntimeInstallation? ReadInstallation(RuntimeKind kind, string directory, InstalledRuntime manifest) =>
        manifest.Paths is [var executablePath, var managerPath] && manifest.Version is not null &&
        ResolveChild(directory, executablePath) is { } executable && ResolveChild(directory, managerPath) is { } manager
            ? CreateInstallation(kind, executable, manager, manifest.Version)
            : null;

    private static string? ResolveChild(string directory, string relative)
    {
        if (string.IsNullOrWhiteSpace(relative) || Path.IsPathRooted(relative)) return null;
        var path = Path.GetFullPath(relative, directory);
        return path.StartsWith(directory + Path.DirectorySeparatorChar, StringComparison.Ordinal) && File.Exists(path)
            ? path
            : null;
    }

    private async Task<RuntimeInstallation?> FindSystemAsync(RuntimeKind kind, Func<Version, bool> matches,
        CancellationToken cancellationToken)
    {
        var directories = systemDirectories().Where(Path.IsPathFullyQualified).Distinct(
            OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal).ToArray();
        var names = kind == RuntimeKind.NodeJs ? new[] { "node" } : ["python3", "python"];
        var uv = kind == RuntimeKind.Python ? await FindSystemUvAsync(directories, cancellationToken) : null;
        if (kind == RuntimeKind.Python && uv is null) return null;

        foreach (var name in names)
        {
            await foreach (var executable in RuntimeExecutableSearch.FindAsync(name, directories, useStandardLocations,
                               cancellationToken))
            {
                if (!isNativeExecutable(executable)) continue;
                var manager = uv ?? NpmInstallation.FindCli(Path.GetDirectoryName(executable)!);
                if (manager is null ||
                    await ProbeRuntimeAsync(kind, executable, cancellationToken) is not { } version || !matches(version))
                    continue;

                return CreateInstallation(kind, executable, manager, version);
            }
        }

        return null;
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

    private static RuntimeInstallation CreateInstallation(RuntimeKind kind, string executable, string manager, Version version) =>
        kind == RuntimeKind.NodeJs
            ? new RuntimeInstallation(executable, version, executable, [manager])
            : new RuntimeInstallation(executable, version, manager, []);

    // A major/minor request is equivalent to that release with a zero patch.
    private static bool InRange(Version version, Version? minimum, Version? maximum) =>
        (minimum is null || version >= Normalize(minimum)) && (maximum is null || version < Normalize(maximum));

    private static Version Normalize(Version version) => version.Build < 0
        ? new Version(version.Major, version.Minor, 0)
        : version;
}
