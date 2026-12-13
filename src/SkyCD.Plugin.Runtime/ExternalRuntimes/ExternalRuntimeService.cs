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

namespace SkyCD.Plugin.Runtime.ExternalRuntimes;

public sealed class ExternalRuntimeService : IRuntimeService
{
    private static readonly HttpClient Http = new() { MaxResponseContentBufferSize = 8 * 1024 * 1024 };
    private static readonly string DefaultRoot = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SkyCD", "runtimes");

    private readonly string root;
    private readonly RuntimeDownloads downloads;
    private readonly SemaphoreSlim operations = new(1);

    static ExternalRuntimeService() => Http.DefaultRequestHeaders.UserAgent.ParseAdd("SkyCD");

    public static ExternalRuntimeService Instance { get; } = new(DefaultRoot, Http);

    internal ExternalRuntimeService(string root, HttpClient http)
    {
        this.root = Path.GetFullPath(root);
        downloads = new RuntimeDownloads(http);
    }

    private sealed record InstalledRuntime(Version Version, string[] Paths, DateTimeOffset Installed);

    public async Task<RuntimeInstallation> ResolveAsync(RuntimeKind kind, Version? minimumVersion = null,
        Version? maximumVersionExclusive = null, CancellationToken cancellationToken = default)
    {
        if (minimumVersion is not null && maximumVersionExclusive is not null &&
            minimumVersion >= maximumVersionExclusive)
            throw new ArgumentOutOfRangeException(nameof(maximumVersionExclusive));

        bool Matches(Version version) => InRange(version, minimumVersion, maximumVersionExclusive);
        await operations.WaitAsync(cancellationToken);
        try
        {
            using var lease = await LockInstallationAsync(cancellationToken);
            var installed = ReadManaged(kind).FirstOrDefault(item => Matches(item.Version));
            if (installed is not null) return installed;

            var system = await FindSystemAsync(kind, Matches, cancellationToken);
            return system ?? await InstallAsync(kind, minimumVersion, maximumVersionExclusive, cancellationToken);
        }
        finally
        {
            operations.Release();
        }
    }

    public async Task<(RuntimeInstallation? Managed, RuntimeInstallation? System)> InspectAsync(RuntimeKind kind,
        CancellationToken cancellationToken)
    {
        await operations.WaitAsync(cancellationToken);
        try
        {
            using var lease = await LockInstallationAsync(cancellationToken);
            return (ReadManaged(kind).FirstOrDefault(), await FindSystemAsync(kind, _ => true, cancellationToken));
        }
        finally
        {
            operations.Release();
        }
    }

    public async Task InstallOrUpdateAsync(RuntimeKind kind, CancellationToken cancellationToken)
    {
        await operations.WaitAsync(cancellationToken);
        try
        {
            using var lease = await LockInstallationAsync(cancellationToken);
            await InstallAsync(kind, null, null, cancellationToken);
        }
        finally
        {
            operations.Release();
        }
    }

    public async Task RemoveAsync(RuntimeKind kind, CancellationToken cancellationToken)
    {
        await operations.WaitAsync(cancellationToken);
        try
        {
            using var lease = await LockInstallationAsync(cancellationToken);
            var directory = KindRoot(kind);
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
        finally
        {
            operations.Release();
        }
    }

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
                await ProbeAsync(executable, timeout.Token) is not { } found ||
                !InRange(found, minimum, maximum))
                throw new RuntimeUnavailableException(kind);

            if (previous is not null && (previous.Version > found || previous.Version == found &&
                await ProbeAsync(manager, timeout.Token) <= await ProbeAsync(previous.PackageManagerPath, timeout.Token)))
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

    private static async Task<RuntimeInstallation?> FindSystemAsync(RuntimeKind kind, Func<Version, bool> matches,
        CancellationToken cancellationToken)
    {
        var windows = OperatingSystem.IsWindows();
        var directories = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator)
            .Where(Path.IsPathFullyQualified).Distinct().ToArray();
        var names = kind == RuntimeKind.NodeJs ? new[] { "node" } : ["python3", "python"];
        var uv = kind == RuntimeKind.Python ? directories.Select(path => Path.Combine(path, windows ? "uv.exe" : "uv"))
            .FirstOrDefault(File.Exists) : null;

        foreach (var directory in directories)
        {
            var manager = kind == RuntimeKind.Python ? uv : windows
                ? Path.Combine(directory, "node_modules", "npm", "bin", "npm-cli.js")
                : Path.Combine(directory, "npm");
            if (manager is null || !File.Exists(manager)) continue;
            foreach (var name in names)
            {
                var executable = Path.Combine(directory, windows ? name + ".exe" : name);
                if (windows && directory.EndsWith("WindowsApps", StringComparison.OrdinalIgnoreCase)) continue;
                if (!File.Exists(executable) || await ProbeAsync(executable, cancellationToken) is not { } version ||
                    !matches(version)) continue;
                return kind == RuntimeKind.NodeJs && !windows
                    ? new RuntimeInstallation(executable, version, manager, [])
                    : CreateInstallation(kind, executable, manager, version);
            }
        }

        return null;
    }

    private static async Task<Version?> ProbeAsync(string path, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(3));
        try
        {
            var output = await RuntimeProcess.RunAsync(path, ["--version"], timeout.Token);
            var value = output switch
            {
                string python when python.StartsWith("Python ", StringComparison.Ordinal) => python[7..],
                string uv when uv.StartsWith("uv ", StringComparison.Ordinal) => uv[3..].Split(' ', 2)[0],
                _ => output?.TrimStart('v')
            };
            return Version.TryParse(value, out var version) ? version : null;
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
