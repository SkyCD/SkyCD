using SkyCD.Runtime.PluginMarketplace;
using Microsoft.Extensions.Logging.Abstractions;
using SkyCD.Plugin.Runtime.Hosting;
using NuGet.Versioning;
using System;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;
using DryIoc;
using SkyCD.App.DependencyInjection;
using SkyCD.Core.Plugins.Installation;
using SkyCD.Database.CouchbaseLite;
using SkyCD.Documents;
using SkyCD.Documents.Repository;
using SkyCD.Runtime.PluginMarketplace.Installation;
using SkyCD.TestSupport;
using Xunit;

namespace SkyCD.App.Tests;

public sealed class ConfiguredPluginInstallerTests : IDisposable
{
    private const string SourceUrl = "https://example.invalid/v3/index.json";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly AppDataSandbox sandbox = new();
    private readonly string? previousPluginStateDirectory =
        Environment.GetEnvironmentVariable(PluginRootResolver.PluginStateDirectoryEnvironmentVariable);

    public ConfiguredPluginInstallerTests()
    {
        Environment.SetEnvironmentVariable(PluginRootResolver.PluginStateDirectoryEnvironmentVariable,
            Path.Combine(sandbox.Root, "plugin-state"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task InstallCreatesConfiguredFolderOrReportsWhyItCannot(bool blockedByFile)
    {
        using var container = new Container();
        HostDatabaseSetup.RegisterServices(container);
        var repository = (AppOptionsDocumentRepository)container.Resolve<RepositoryManager>()
            .For<AppOptionsDocument>();
        var parent = Path.Combine(sandbox.Root, "custom");
        var destination = Path.Combine(parent, "plugins");
        if (blockedByFile)
        {
            File.WriteAllText(parent, "blocks folder creation");
        }

        var options = repository.GetOrCreateAppOptions();
        options.PluginPath = destination;
        repository.Save(AppOptionsDocument.DocumentId, options);
        using var marketplace = new PluginMarketplaceFactory(new PluginRuntimeProfile(new NuGetVersion(3, 0, 0))).Create();
        var installer = new ConfiguredPluginInstaller(repository, marketplace, NullLogger<PluginInstallService>.Instance);

        // An invalid version stops the package before any network request.
        var result = await installer.StageInstallAsync(new PluginPackageRequest(
            "https://example.invalid/v3/index.json", "SkyCD.Plugin.Feature.Test", "invalid"));

        Assert.False(result.IsSuccess);
        if (blockedByFile)
        {
            Assert.Equal(PluginInstallFailureReason.DestinationUnavailable, result.FailureReason);
            Assert.Contains(destination, result.Message ?? string.Empty, StringComparison.Ordinal);
            Assert.False(Directory.Exists(destination));
        }
        else
        {
            Assert.True(Directory.Exists(destination));
            Assert.Equal(PluginInstallFailureReason.PackageIdentityMismatch, result.FailureReason);
        }
    }

    [Fact]
    public void PluginRoots_IncludeAndDeduplicateTheLegacyMarketplaceRoot()
    {
        using var container = new Container();
        HostDatabaseSetup.RegisterServices(container);
        var repository = (AppOptionsDocumentRepository)container.Resolve<RepositoryManager>()
            .For<AppOptionsDocument>();
        var pluginRoot = Path.Combine(sandbox.Root, "plugins");
        var legacyRoot = PluginRootResolver.LegacyMarketplaceRoot;
        var options = repository.GetOrCreateAppOptions();
        options.PluginPath = string.Join(Path.PathSeparator, pluginRoot, legacyRoot,
            Path.Combine(pluginRoot, "."));
        repository.Save(AppOptionsDocument.DocumentId, options);
        using var marketplace = new PluginMarketplaceFactory(new PluginRuntimeProfile(new NuGetVersion(3, 0, 0))).Create();
        var installer = new ConfiguredPluginInstaller(repository, marketplace, NullLogger<PluginInstallService>.Instance);

        Assert.Equal([pluginRoot, legacyRoot], installer.GetPluginRoots());
    }

    [Fact]
    public async Task ExternalFolderUninstallUsesTheConfiguredRootAndRefusesOtherFolders()
    {
        using var container = new Container();
        HostDatabaseSetup.RegisterServices(container);
        var repository = (AppOptionsDocumentRepository)container.Resolve<RepositoryManager>()
            .For<AppOptionsDocument>();
        var pluginRoot = Path.Combine(sandbox.Root, "plugins");
        var options = repository.GetOrCreateAppOptions();
        options.PluginPath = pluginRoot;
        repository.Save(AppOptionsDocument.DocumentId, options);
        using var marketplace = new PluginMarketplaceFactory(new PluginRuntimeProfile(new NuGetVersion(3, 0, 0))).Create();
        var installer = new ConfiguredPluginInstaller(repository, marketplace, NullLogger<PluginInstallService>.Instance);
        var folder = Path.Combine(pluginRoot, "abeMeda");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "Abe.dll"), "manual");
        var outside = Directory.CreateDirectory(Path.Combine(sandbox.Root, "outside")).FullName;

        Assert.Contains(pluginRoot, installer.GetPluginRoots());

        var removed = await installer.UninstallExternalFolderAsync("skycd.plugin.abemeda", folder);
        var refused = await installer.UninstallExternalFolderAsync("skycd.plugin.abemeda", outside);

        Assert.True(removed.IsSuccess, removed.Message);
        Assert.False(Directory.Exists(folder));
        Assert.False(refused.IsSuccess);
        Assert.Equal(PluginInstallFailureReason.UnsafeInstallPath, refused.FailureReason);
        Assert.True(Directory.Exists(outside));
    }

    [Fact]
    public async Task ReorderedFoldersRetainInstallAndPendingOperationOwnership()
    {
        const string pluginId = "SkyCD.Plugin.Feature.Test";
        const string packageId = "SkyCD.SamplePackage";
        const string cancelId = "SkyCD.Plugin.Feature.Cancel";
        using var container = new Container();
        HostDatabaseSetup.RegisterServices(container);
        var repository = (AppOptionsDocumentRepository)container.Resolve<RepositoryManager>()
            .For<AppOptionsDocument>();
        var firstPath = Path.Combine(sandbox.Root, "first");
        var secondPath = Path.Combine(sandbox.Root, "second");
        var hostVersion = NuGetVersion.Parse("3.0.0-beta.2+build.7");
        var originalLayout = new PluginInstallLayout(firstPath,
            Path.Combine(firstPath + ".skycd-staging", "3.0.0"));
        var installFolder = originalLayout.ResolveInstallFolder(pluginId);
        Directory.CreateDirectory(installFolder);
        WriteJson(originalLayout.ResolveReceiptPath(installFolder), new PluginInstallReceipt
        {
            PluginId = pluginId,
            SourceUrl = SourceUrl,
            PackageId = packageId,
            Version = "1.0.0",
            EntryAssemblyPath = "Test.dll",
            EntryAssemblyName = "Test",
            AssemblyVersion = "1.0.0.0",
            InstalledAt = DateTimeOffset.UnixEpoch
        });
        var options = repository.GetOrCreateAppOptions();
        options.PluginPath = string.Join(Path.PathSeparator, firstPath, secondPath);
        repository.Save(AppOptionsDocument.DocumentId, options);
        using var marketplace = new PluginMarketplaceFactory(new PluginRuntimeProfile(hostVersion)).Create();
        var installer = new ConfiguredPluginInstaller(repository, marketplace, NullLogger<PluginInstallService>.Instance);
        Assert.Equal(PluginInstallOperationStatus.Installed, installer.GetInstallState(pluginId).Status);

        options.PluginPath = string.Join(Path.PathSeparator, secondPath, firstPath, Path.Combine(firstPath, "."));
        repository.Save(AppOptionsDocument.DocumentId, options);
        Assert.Equal(PluginInstallOperationStatus.Installed, installer.GetInstallState(pluginId).Status);
        Assert.Equal(PluginInstallOperationStatus.Installed, installer.GetInstallStates()[pluginId].Status);

        // A bad version ends validation without network requests or modifying the installed package.
        var update = await installer.StageInstallAsync(new PluginPackageRequest(SourceUrl, packageId, "invalid"));
        Assert.Equal(PluginInstallFailureReason.PackageIdentityMismatch, update.FailureReason);
        Assert.False(Directory.Exists(secondPath));

        var pendingPath = WritePending(originalLayout, pluginId, packageId);
        var cancelPath = WritePending(originalLayout, cancelId, cancelId);
        Assert.Equal(PluginInstallOperationStatus.PendingRestart, installer.GetInstallState(pluginId).Status);
        var canceled = await installer.CancelPendingAsync(cancelId);
        Assert.True(canceled.IsSuccess);
        Assert.False(File.Exists(cancelPath));

        // This marker represents activation that already wrote its receipt before the host stopped.
        var applied = Assert.Single(await installer.ApplyPendingAsync());
        Assert.True(applied.IsSuccess, applied.Message);
        Assert.False(File.Exists(pendingPath));
        Assert.Equal(PluginInstallOperationStatus.Installed, installer.GetInstallState(pluginId).Status);

        var removed = await installer.UninstallAsync(pluginId);
        Assert.True(removed.IsSuccess, removed.Message);
        Assert.False(Directory.Exists(installFolder));
        Assert.Equal(PluginInstallOperationStatus.NotInstalled, installer.GetInstallState(pluginId).Status);
    }

    private static string WritePending(PluginInstallLayout layout, string pluginId, string packageId)
    {
        var path = layout.ResolvePendingPath(pluginId);
        WriteJson(path, new PluginInstallOperation
        {
            PluginId = pluginId,
            Status = PluginInstallOperationStatus.PendingRestart,
            SourceUrl = SourceUrl,
            PackageId = packageId.ToLowerInvariant(),
            Version = "1.0.0",
            StagedAt = DateTimeOffset.UnixEpoch,
            EntryAssemblyPath = "Test.dll",
            ClaimedPluginIds = [pluginId]
        });
        return path;
    }

    private static void WriteJson<T>(string path, T document)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, JsonSerializer.Serialize(document, JsonOptions));
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable(PluginRootResolver.PluginStateDirectoryEnvironmentVariable,
            previousPluginStateDirectory);
        sandbox.Dispose();
    }
}
