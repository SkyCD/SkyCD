using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using SkyCD.App.Plugins;
using SkyCD.Plugin.Runtime.Documents;
using SkyCD.Runtime.PluginMarketplace.Installation;
using SkyCD.Presentation.Plugins;
using SkyCD.TestSupport;
using Xunit;

namespace SkyCD.App.Tests;

public sealed class ExternalPluginRemovalServiceTests : IDisposable
{
    private const string PluginId = "skycd.plugin.abemeda";

    private readonly TestWorkspace workspace = new();
    private readonly FakeContext context = new();

    private string PluginRoot => Path.Combine(workspace.Root, "plugins");

    public ExternalPluginRemovalServiceTests()
    {
        context.Roots.Add(PluginRoot);
    }

    public void Dispose() => workspace.Dispose();

    private ExternalPluginRemovalService CreateService() =>
        new(context, NullLogger<ExternalPluginRemovalService>.Instance);

    private string CreatePlugin(string folderName, string fileName = "Abe.dll")
    {
        var folder = Path.Combine(PluginRoot, folderName);
        Directory.CreateDirectory(folder);
        var assemblyPath = Path.Combine(folder, fileName);
        File.WriteAllText(assemblyPath, "plugin");
        context.Descriptors.Add(new PluginDocument
        {
            Id = PluginId,
            AssemblyPath = assemblyPath,
            InstallFolder = folder
        });
        return folder;
    }

    [Fact]
    public async Task Remove_DeletesTheFolderAndDropsTheRegistration()
    {
        var folder = CreatePlugin("abeMeda");
        context.Uninstall = (id, target, _) =>
        {
            Directory.Delete(target, recursive: true);
            return Task.FromResult(PluginInstallResult.Success(PluginInstallState.NotInstalled(id)));
        };

        var result = await CreateService().RemoveAsync(PluginId);

        Assert.Equal(ExternalPluginRemovalStatus.Removed, result.Status);
        Assert.False(Directory.Exists(folder));
        Assert.Equal([PluginId], context.RemovedRegistrations);
    }

    [Fact]
    public async Task Remove_MissingFiles_DropsOnlyTheRegistration()
    {
        context.Descriptors.Add(new PluginDocument
        {
            Id = PluginId,
            AssemblyPath = Path.Combine(PluginRoot, "gone", "Abe.dll"),
            InstallFolder = Path.Combine(PluginRoot, "gone")
        });

        var result = await CreateService().RemoveAsync(PluginId);

        Assert.Equal(ExternalPluginRemovalStatus.FilesAlreadyGone, result.Status);
        Assert.Equal([PluginId], context.RemovedRegistrations);
        Assert.DoesNotContain(PluginId, context.UninstalledCalls);
    }

    [Fact]
    public async Task Remove_SharedFolder_DeletesOnlyTheEntryAssembly()
    {
        var folder = CreatePlugin("abeMeda");
        File.WriteAllText(Path.Combine(folder, "Other.dll"), "other");
        context.Descriptors.Add(new PluginDocument
        {
            Id = "skycd.plugin.other",
            AssemblyPath = Path.Combine(folder, "Other.dll"),
            InstallFolder = folder
        });

        var result = await CreateService().RemoveAsync(PluginId);

        Assert.Equal(ExternalPluginRemovalStatus.FilesLeftBehind, result.Status);
        Assert.False(File.Exists(Path.Combine(folder, "Abe.dll")));
        Assert.True(File.Exists(Path.Combine(folder, "Other.dll")));
        Assert.Equal([PluginId], context.RemovedRegistrations);
    }

    [Fact]
    public async Task Remove_RefusedByTheInstaller_KeepsFilesAndRegistration()
    {
        CreatePlugin("abeMeda");
        context.Uninstall = (id, _, _) =>
            Task.FromResult(PluginInstallResult.Failure(PluginInstallFailureReason.NotCatalogOwned,
                "receipt appeared", PluginInstallState.NotInstalled(id)));

        var result = await CreateService().RemoveAsync(PluginId);

        Assert.Equal(ExternalPluginRemovalStatus.FilesKept, result.Status);
        Assert.Empty(context.RemovedRegistrations);
    }

    [Fact]
    public async Task Remove_DeletionFailure_KeepsFilesAndRegistration()
    {
        CreatePlugin("abeMeda");
        context.Uninstall = (id, _, _) =>
            Task.FromResult(PluginInstallResult.Failure(PluginInstallFailureReason.DestinationUnavailable,
                "files in use", PluginInstallState.NotInstalled(id)));

        var result = await CreateService().RemoveAsync(PluginId);

        Assert.Equal(ExternalPluginRemovalStatus.Failed, result.Status);
        Assert.Equal(PluginInstallFailureReason.DestinationUnavailable, result.FailureReason);
        Assert.Empty(context.RemovedRegistrations);
    }

    [Fact]
    public async Task Remove_AmbiguousLocations_ChangesNothing()
    {
        foreach (var folderName in new[] { "first", "second" })
        {
            var folder = Path.Combine(PluginRoot, folderName);
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "Abe.dll"), "plugin");
        }

        context.Descriptors.Add(new PluginDocument
        {
            Id = PluginId,
            AssemblyPath = Path.Combine(PluginRoot, "first", "Abe.dll")
        });

        var result = await CreateService().RemoveAsync(PluginId);

        Assert.Equal(ExternalPluginRemovalStatus.FilesUnlocated, result.Status);
        Assert.Empty(context.RemovedRegistrations);
        Assert.True(File.Exists(Path.Combine(PluginRoot, "first", "Abe.dll")));
        Assert.True(File.Exists(Path.Combine(PluginRoot, "second", "Abe.dll")));
    }

    private sealed class FakeContext : IExternalPluginRemovalContext
    {
        public List<PluginDocument> Descriptors { get; } = [];

        public List<(string PluginId, string AssemblyLocation)> Discovered { get; } = [];

        public List<string> Roots { get; } = [];

        public List<string> RemovedRegistrations { get; } = [];

        public List<string> UninstalledCalls { get; } = [];

        public Func<string, string, CancellationToken, Task<PluginInstallResult>> Uninstall { get; set; } =
            (id, _, _) => Task.FromResult(PluginInstallResult.Success(PluginInstallState.NotInstalled(id)));

        public IReadOnlyList<PluginDocument> GetPluginDescriptors() => Descriptors;

        public IReadOnlyList<(string PluginId, string AssemblyLocation)> GetDiscoveredPluginLocations() =>
            Discovered;

        public IReadOnlyList<string> GetPluginRoots() => Roots;

        public Task<PluginInstallResult> UninstallExternalFolderAsync(string pluginId, string folder,
            CancellationToken cancellationToken)
        {
            UninstalledCalls.Add(pluginId);
            return Uninstall(pluginId, folder, cancellationToken);
        }

        public bool RemovePluginRegistration(string pluginId)
        {
            RemovedRegistrations.Add(pluginId);
            return true;
        }
    }
}
