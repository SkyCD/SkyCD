using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Database.CouchbaseLite.Repository;
using SkyCD.Plugin.Runtime.Documents;
using SkyCD.Plugin.Runtime.ExternalRuntimes.Exceptions;
using SkyCD.Runtime.Environments.Exceptions;
using SkyCD.Runtime.Environments.Management;
using SkyCD.Runtime.Environments.Models;
using SkyCD.Runtime.Environments.Providers;
using SkyCD.SDK.Services;
using EnvironmentManager = SkyCD.Runtime.Environments.Management.IRuntimeManager;
using LegacyManager = SkyCD.SDK.Services.IRuntimeManager;

namespace SkyCD.Plugin.Runtime.ExternalRuntimes;

/// <summary>Connects shared environment management to SkyCD preferences, ownership and plugin service lifetimes.</summary>
public sealed class ExternalRuntimeService : EnvironmentManager
{
    private static readonly string DefaultRoot = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SkyCD", "runtimes");

    private readonly string root;
    private readonly RuntimeManager manager;
    private readonly IRepository<RuntimeUsageDocument>? usageRepository;
    private readonly ConcurrentDictionary<string, RuntimeUsageDocument> transientUsage = new(StringComparer.OrdinalIgnoreCase);
    private readonly SemaphoreSlim operations = new(1);
    private readonly object serviceGate = new();
    private readonly Dictionary<RuntimeServiceProcess, string?> runtimeServices = [];
    private bool exiting;

    public static ExternalRuntimeService Instance { get; } = new(DefaultRoot);

    public ExternalRuntimeService(IRepository<RuntimeUsageDocument> usageRepository) : this(DefaultRoot, usageRepository: usageRepository)
    {
    }

    internal ExternalRuntimeService(string root, HttpClient? http = null,
        IRepository<RuntimeUsageDocument>? usageRepository = null, IEnumerable<IRuntimeProvider>? providers = null)
    {
        this.root = Path.GetFullPath(root);
        this.usageRepository = usageRepository;
        manager = new RuntimeManager(this.root, http, provider =>
        {
            var usage = GetUsage(provider.Id);
            return new RuntimePreference(usage.PreferLocal, usage.PreferredSystemPath);
        }, providers);
    }

    public IReadOnlyCollection<Type> SupportedProviderTypes => manager.SupportedProviderTypes;

    public string GetProviderId(Type providerType) => manager.GetProvider(providerType).Id;

    public bool IsUsed(Type providerType)
    {
        var usage = GetUsage(providerType);
        return usage.PluginIds.Length > 0 || usage.ManuallyInstalled || usage.CleanupPending;
    }

    public IReadOnlyList<RuntimeRequirement> ReadRequirements(string assemblyPath) =>
        PluginRuntimeRequirementReader.Read(assemblyPath, SupportedProviderTypes);

    public EnvironmentManager ForEnvironmentPlugin(string pluginId) => new PluginEnvironmentManager(this, pluginId);

    public LegacyManager ForPlugin(string pluginId) => new LegacyRuntimeManager(this, pluginId);

    public Task<string?> ResolveRuntimePathAsync(Type providerType, Version? minimumVersion = null,
        CancellationToken cancellationToken = default) =>
        ResolveForPluginAsync(null, providerType, minimumVersion, cancellationToken);

    internal Task<string?> ResolveForPluginAsync(string? pluginId, Type providerType, Version? minimum,
        CancellationToken cancellationToken) => WithLockAsync(async () =>
    {
        var executable = await manager.ResolveRuntimePathAsync(providerType, minimum, cancellationToken);
        if (executable is not null && pluginId is not null)
        {
            var usage = GetUsage(providerType);
            if (!usage.PluginIds.Contains(pluginId, StringComparer.OrdinalIgnoreCase))
            {
                usage.PluginIds = [.. usage.PluginIds, pluginId];
                usage.CleanupPending = false;
                SaveUsage(usage);
            }
        }

        return executable;
    }, cancellationToken);

    public Task<string?> ResolveManagerPathAsync(Type providerType, string runtimePath, CancellationToken cancellationToken = default) =>
        manager.ResolveManagerPathAsync(providerType, runtimePath, cancellationToken);

    public Task<IReadOnlyList<string>?> ResolveManagerArgsAsync(Type providerType, string runtimePath, CancellationToken cancellationToken = default) =>
        manager.ResolveManagerArgsAsync(providerType, runtimePath, cancellationToken);

    public Task<RuntimeLaunch?> ResolveManagerLaunchAsync(Type providerType, string runtimePath, CancellationToken cancellationToken = default) =>
        manager.ResolveManagerLaunchAsync(providerType, runtimePath, cancellationToken);

    public Task<RuntimeLaunch?> ResolveRuntimeLaunchAsync(Type providerType, string runtimePath, CancellationToken cancellationToken = default) =>
        manager.ResolveRuntimeLaunchAsync(providerType, runtimePath, cancellationToken);

    public Task<int?> RunRuntimeAsync(Type providerType, string runtimePath, IReadOnlyList<string> arguments,
        string workingDirectory, IReadOnlyDictionary<string, string?>? environment = null, CancellationToken cancellationToken = default) =>
        manager.RunRuntimeAsync(providerType, runtimePath, arguments, workingDirectory, environment, cancellationToken);

    public Task<int?> RunManagerAsync(Type providerType, string runtimePath, IReadOnlyList<string> arguments,
        string workingDirectory, IReadOnlyDictionary<string, string?>? environment = null, CancellationToken cancellationToken = default) =>
        manager.RunManagerAsync(providerType, runtimePath, arguments, workingDirectory, environment, cancellationToken);

    internal Task<IRuntimeServiceHandle?> StartServiceForPluginAsync(string? pluginId, Type providerType,
        string runtimePath, IReadOnlyList<string> arguments, string workingDirectory,
        IReadOnlyDictionary<string, string?>? environment, CancellationToken cancellationToken) =>
        WithLockAsync<IRuntimeServiceHandle?>(async () =>
        {
            var launch = await manager.ResolveRuntimeLaunchAsync(providerType, runtimePath, cancellationToken);
            if (launch is null) return null;

            var start = RuntimeProcess.CreateLaunch(launch.ExecutablePath, launch.PrefixArguments.Concat(arguments),
                workingDirectory, launch.Environment, environment);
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

    public async Task<RuntimeStatus> InspectAsync(Type providerType, CancellationToken cancellationToken)
    {
        var status = await manager.InspectAsync(providerType, cancellationToken);
        return new RuntimeStatus(status.Local, status.SystemInstallations, status.ActiveSystemPath, status.PreferLocal,
            status.LocalManagerVersion, GetUsage(providerType).PluginIds);
    }

    public Task SetPreferredSystemAsync(Type providerType, string executablePath, CancellationToken cancellationToken) =>
        WithLockAsync(async () =>
        {
            var status = await manager.InspectAsync(providerType, cancellationToken);
            var provider = manager.GetProvider(providerType);
            var comparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
            var selected = status.SystemInstallations.FirstOrDefault(system => comparer.Equals(
                provider.GetSystemIdentity(system.Installation.ExecutablePath), provider.GetSystemIdentity(executablePath)));
            if (selected is null) throw new RuntimeUnavailableException(provider.Id);
            var usage = GetUsage(providerType);
            usage.PreferLocal = false;
            usage.PreferredSystemPath = selected.Installation.ExecutablePath;
            SaveUsage(usage);
            return true;
        }, cancellationToken);

    public Task InstallOrUpdateAsync(Type providerType, CancellationToken cancellationToken) =>
        WithLockAsync(async () =>
        {
            var alreadyInstalled = (await manager.InspectAsync(providerType, cancellationToken)).Local is not null;
            await manager.InstallOrUpdateAsync(providerType, cancellationToken);
            var usage = GetUsage(providerType);
            if (!alreadyInstalled) usage.ManuallyInstalled = true;
            usage.CleanupPending = false;
            SaveUsage(usage);
            return true;
        }, cancellationToken);

    public Task SetPreferredSourceAsync(Type providerType, bool preferLocal, CancellationToken cancellationToken) =>
        WithLockAsync(async () =>
        {
            var usage = GetUsage(providerType);
            if (preferLocal && (await manager.InspectAsync(providerType, cancellationToken)).Local is null)
            {
                await manager.InstallOrUpdateAsync(providerType, cancellationToken);
                usage.ManuallyInstalled = true;
                usage.CleanupPending = false;
            }

            usage.PreferLocal = preferLocal;
            SaveUsage(usage);
            return true;
        }, cancellationToken);

    public Task RemoveAsync(Type providerType, CancellationToken cancellationToken) =>
        WithLockAsync(async () =>
        {
            var usage = GetUsage(providerType);
            if (usage.PluginIds.Length > 0) throw new RuntimeInUseException(usage.Id);
            await manager.RemoveAsync(providerType, cancellationToken);
            usage.ManuallyInstalled = false;
            usage.CleanupPending = false;
            usage.PreferLocal = false;
            SaveUsage(usage);
            return true;
        }, cancellationToken);

    public Task<T> ActivatePluginAsync<T>(string pluginId, IReadOnlyList<RuntimeRequirement> requirements,
        Func<T> activate, Func<T, bool> succeeded, CancellationToken cancellationToken) =>
        WithLockAsync(async () =>
        {
            var added = new HashSet<Type>();
            var success = false;
            try
            {
                foreach (var requirement in requirements)
                {
                    var usage = GetUsage(requirement.ProviderType);
                    var alreadyOwned = usage.PluginIds.Contains(pluginId, StringComparer.OrdinalIgnoreCase);
                    if (!alreadyOwned)
                    {
                        added.Add(requirement.ProviderType);
                        usage.PluginIds = [.. usage.PluginIds, pluginId];
                        usage.CleanupPending = false;
                        SaveUsage(usage);
                    }

                    await manager.EnsureRuntimeAsync(requirement.ProviderType, requirement.Minimum,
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
                        try { await PruneUnusedAsync(CancellationToken.None); }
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
            foreach (var kind in manager.SupportedProviderTypes) MarkReleased(kind, pluginId);
            await PruneUnusedAsync(CancellationToken.None);
            return true;
        }, CancellationToken.None);

    private void MarkReleased(Type providerType, string pluginId)
    {
        var usage = GetUsage(providerType);
        var remaining = usage.PluginIds.Where(id => !string.Equals(id, pluginId, StringComparison.OrdinalIgnoreCase))
            .ToArray();
        if (remaining.Length != usage.PluginIds.Length)
        {
            usage.PluginIds = remaining;
            usage.CleanupPending = remaining.Length == 0 && !usage.ManuallyInstalled;
            SaveUsage(usage);
        }
    }

    public Task RetryCleanupAsync(CancellationToken cancellationToken) => WithLockAsync(async () =>
    {
        await PruneUnusedAsync(cancellationToken);
        return true;
    }, cancellationToken);

    private async Task PruneUnusedAsync(CancellationToken cancellationToken)
    {
        Exception? failure = null;
        foreach (var providerType in manager.SupportedProviderTypes)
        {
            var usage = GetUsage(providerType);
            if (!usage.CleanupPending || usage.ManuallyInstalled || usage.PluginIds.Length > 0) continue;
            try
            {
                await manager.RemoveAsync(providerType, cancellationToken);
                usage.PreferLocal = false;
                usage.CleanupPending = false;
                SaveUsage(usage);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                failure ??= exception;
            }
        }

        if (failure is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(failure);
    }

    private RuntimeUsageDocument GetUsage(Type providerType) => GetUsage(manager.GetProvider(providerType).Id);

    private RuntimeUsageDocument GetUsage(string id) => usageRepository is null
        ? transientUsage.GetOrAdd(id, static key => new RuntimeUsageDocument { Id = key })
        : usageRepository.Get(id) ?? new RuntimeUsageDocument { Id = id };

    private void SaveUsage(RuntimeUsageDocument usage)
    {
        if (usageRepository is null) transientUsage[usage.Id] = usage;
        else usageRepository.Save(usage.Id, usage);
    }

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

    private async Task<FileStream> LockInstallationAsync(CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(root);
        var lockPath = Path.Combine(root, ".usage.lock");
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

}
