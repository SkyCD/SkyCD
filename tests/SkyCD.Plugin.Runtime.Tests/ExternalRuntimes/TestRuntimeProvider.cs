using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Runtime.Environments.Models;
using SkyCD.Runtime.Environments.Providers;
using SkyCD.Runtime.Environments.Providers.NodeJs;

namespace SkyCD.Plugin.Runtime.Tests.ExternalRuntimes;

internal sealed class TestRuntimeProvider(IReadOnlyList<RuntimeInstallation> systemInstallations) : IRuntimeProvider
{
    private readonly NodeJsRuntimeProvider node = new();

    public string Id => node.Id;
    public string StorageDirectoryName => node.StorageDirectoryName;
    public Version? MinimumSupportedVersion => null;

    public async IAsyncEnumerable<RuntimeInstallation> DiscoverSystemAsync([EnumeratorCancellation] CancellationToken cancellationToken)
    {
        foreach (var installation in systemInstallations.Where(installation => File.Exists(installation.ExecutablePath)))
        {
            cancellationToken.ThrowIfCancellationRequested();
            yield return await Task.FromResult(installation);
        }
    }

    public string GetSystemIdentity(string executablePath) => node.GetSystemIdentity(executablePath);
    public Task<Version?> ProbeRuntimeVersionAsync(string executablePath, CancellationToken cancellationToken) =>
        node.ProbeRuntimeVersionAsync(executablePath, cancellationToken);

    public Task<Version?> ProbeManagerVersionAsync(string managerPath, CancellationToken cancellationToken) =>
        node.ProbeManagerVersionAsync(managerPath, cancellationToken);

    public Task<RuntimeInstallPaths?> InstallAsync(string directory, Version? minimumVersion, Version? currentVersion,
        HttpClient http, CancellationToken cancellationToken) => node.InstallAsync(directory, minimumVersion, currentVersion, http, cancellationToken);

    public RuntimeLaunch CreateRuntimeLaunch(RuntimeInstallation installation) => node.CreateRuntimeLaunch(installation);

    public RuntimeLaunch? CreateManagerLaunch(RuntimeInstallation installation, string storageDirectory) =>
        node.CreateManagerLaunch(installation, storageDirectory);
}
