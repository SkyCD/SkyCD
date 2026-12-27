using NuGet.Versioning;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using SkyCD.Plugin.Runtime.Hosting;
using SkyCD.Runtime.PluginMarketplace.Installation;
using SkyCD.TestSupport;
using Xunit;

namespace SkyCD.Core.Tests.Installation;

/// <summary>
/// Uninstall refuses anything that is not a catalog install folder directly below the plugin root, never deletes
/// outside that root, and leaves the install intact when the files cannot be removed. Every test uses a temporary
/// plugin root; the real plugin directory is never touched.
/// </summary>
public sealed class PluginUninstallTests : IDisposable
{
    private const string PluginId = "skycd.plugin.demo";

    private const string ForeignPluginId = "skycd.plugin.foreign";

    private static readonly NuGetVersion HostVersion = new(3, 5, 0);

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly TestWorkspace workspace = new();

    private string root => workspace.Root;

    public void Dispose()
    {
        workspace.Dispose();
    }

    private string PluginRoot => Path.Combine(root, "plugins");

    private string InstallFolder => Path.Combine(PluginRoot, PluginId);

    private string StagingRoot => Path.Combine(root, "staging", HostVersion.ToString());

    private PluginInstallService CreateService() =>
        new(new PluginInstallLayout(PluginRoot, StagingRoot), HostVersion, new TestLogger<PluginInstallService>(),
            runtimeOptions: PluginRuntimeProfile.Options);

    [Fact]
    public async Task Uninstall_RemovesCatalogFolderReceiptAndInstallState()
    {
        CreateCatalogInstall();

        var result = await CreateService().UninstallAsync(PluginId);

        Assert.True(result.IsSuccess, result.Message);
        Assert.Equal(PluginInstallOperationStatus.NotInstalled, result.Status);
        Assert.Equal(PluginId, result.State.PluginId);
        Assert.False(Directory.Exists(InstallFolder));
        Assert.Empty(CreateService().GetInstallStates());
        Assert.Empty(Directory.GetFileSystemEntries(PluginRoot));
    }

    [Fact]
    public async Task Uninstall_AlsoDiscardsPendingOperationAndBackups()
    {
        CreateCatalogInstall();
        var pendingPath = WritePendingOperation("2.0.0");
        var backup = Path.Combine(PluginRoot, $".backup-{PluginId}-{Guid.NewGuid():N}");
        Directory.CreateDirectory(backup);
        File.WriteAllText(Path.Combine(backup, "Demo.dll"), "old");

        var result = await CreateService().UninstallAsync(PluginId);

        Assert.True(result.IsSuccess, result.Message);
        Assert.False(File.Exists(pendingPath));
        Assert.False(Directory.Exists(backup));
        Assert.False(Directory.Exists(InstallFolder));
    }

    [Fact]
    public async Task ApplyPendingUninstall_RecoversAnInterruptedSameVolumeRename()
    {
        CreateCatalogInstall();
        var uninstallFolder = Path.Combine(PluginRoot, $".uninstall-{PluginId}-{Guid.NewGuid():N}");
        Directory.Move(InstallFolder, uninstallFolder);
        WritePendingOperation("1.0.0", isUninstall: true);

        var result = Assert.Single(await CreateService().ApplyPendingAsync());

        Assert.True(result.IsSuccess, result.Message);
        Assert.Equal(PluginInstallOperationStatus.NotInstalled, result.Status);
        Assert.False(Directory.Exists(InstallFolder));
        Assert.False(Directory.Exists(uninstallFolder));
        Assert.Empty(CreateService().GetInstallStates());
    }

    [Fact]
    public async Task ApplyPendingUninstall_RestoresReceiptAfterInterruptedPartialDelete()
    {
        Directory.CreateDirectory(InstallFolder);
        File.WriteAllText(Path.Combine(InstallFolder, "Demo.dll"), "plugin");
        WritePendingOperation("1.0.0", isUninstall: true);

        var result = Assert.Single(await CreateService().ApplyPendingAsync());

        Assert.True(result.IsSuccess, result.Message);
        Assert.False(Directory.Exists(InstallFolder));
        Assert.Empty(CreateService().GetInstallStates());
    }

    [Fact]
    public async Task Uninstall_RefusesFolderWithoutReceipt_AndKeepsFiles()
    {
        Directory.CreateDirectory(InstallFolder);
        File.WriteAllText(Path.Combine(InstallFolder, "Demo.dll"), "manual");

        var result = await CreateService().UninstallAsync(PluginId);

        Assert.False(result.IsSuccess);
        Assert.Equal(PluginInstallFailureReason.NotCatalogOwned, result.FailureReason);
        Assert.True(File.Exists(Path.Combine(InstallFolder, "Demo.dll")));
    }

    [Fact]
    public async Task UninstallExternalFolder_DeletesFolderWithoutReceipt()
    {
        var folder = Path.Combine(PluginRoot, "abeMeda");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "AbeMeda.dll"), "manual");
        var neighbour = Directory.CreateDirectory(Path.Combine(PluginRoot, ForeignPluginId)).FullName;
        File.WriteAllText(Path.Combine(neighbour, "Foreign.dll"), "other");

        var result = await CreateService().UninstallExternalFolderAsync(PluginId, folder);

        Assert.True(result.IsSuccess, result.Message);
        Assert.False(Directory.Exists(folder));
        Assert.True(File.Exists(Path.Combine(neighbour, "Foreign.dll")));
    }

    [Fact]
    public async Task UninstallExternalFolder_MissingFolderCountsAsNotInstalled()
    {
        var result = await CreateService().UninstallExternalFolderAsync(PluginId,
            Path.Combine(PluginRoot, "abeMeda"));

        Assert.True(result.IsSuccess, result.Message);
        Assert.Equal(PluginInstallOperationStatus.NotInstalled, result.Status);
    }

    [Fact]
    public async Task UninstallExternalFolder_RefusesNestedAndOutsideFolders()
    {
        var nested = Path.Combine(PluginRoot, "vendor", "abeMeda");
        Directory.CreateDirectory(nested);
        File.WriteAllText(Path.Combine(nested, "AbeMeda.dll"), "manual");
        var outside = Directory.CreateDirectory(Path.Combine(root, "outside")).FullName;
        File.WriteAllText(Path.Combine(outside, "keep.txt"), "keep");

        var nestedResult = await CreateService().UninstallExternalFolderAsync(PluginId, nested);
        var outsideResult = await CreateService().UninstallExternalFolderAsync(PluginId, outside);

        Assert.False(nestedResult.IsSuccess);
        Assert.Equal(PluginInstallFailureReason.UnsafeInstallPath, nestedResult.FailureReason);
        Assert.True(File.Exists(Path.Combine(nested, "AbeMeda.dll")));
        Assert.False(outsideResult.IsSuccess);
        Assert.Equal(PluginInstallFailureReason.UnsafeInstallPath, outsideResult.FailureReason);
        Assert.True(File.Exists(Path.Combine(outside, "keep.txt")));
    }

    [Fact]
    public async Task UninstallExternalFolder_RefusesFolderWithReceipt()
    {
        CreateCatalogInstall();

        var result = await CreateService().UninstallExternalFolderAsync(PluginId, InstallFolder);

        Assert.False(result.IsSuccess);
        Assert.Equal(PluginInstallFailureReason.NotCatalogOwned, result.FailureReason);
        Assert.True(File.Exists(Path.Combine(InstallFolder, "Demo.dll")));
    }

    [Fact]
    public async Task UninstallExternalFolder_RefusesUnsafePluginId()
    {
        var folder = Path.Combine(PluginRoot, "abeMeda");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "AbeMeda.dll"), "manual");

        var result = await CreateService().UninstallExternalFolderAsync("../escape", folder);

        Assert.False(result.IsSuccess);
        Assert.Equal(PluginInstallFailureReason.InvalidPluginId, result.FailureReason);
        Assert.True(Directory.Exists(folder));
    }

    [Fact]
    public async Task Uninstall_RefusesUnreadableReceipt_AndKeepsFiles()
    {
        Directory.CreateDirectory(InstallFolder);
        File.WriteAllText(Path.Combine(InstallFolder, "Demo.dll"), "plugin");
        File.WriteAllText(Path.Combine(InstallFolder, PluginInstallLayout.ReceiptFileName), "{ not json");

        var result = await CreateService().UninstallAsync(PluginId);

        Assert.False(result.IsSuccess);
        Assert.Equal(PluginInstallFailureReason.NotCatalogOwned, result.FailureReason);
        Assert.True(File.Exists(Path.Combine(InstallFolder, "Demo.dll")));
    }

    [Fact]
    public async Task Uninstall_RefusesReceiptOfAnotherPlugin_AndKeepsFiles()
    {
        CreateCatalogInstall(receiptPluginId: ForeignPluginId);

        var result = await CreateService().UninstallAsync(PluginId);

        Assert.False(result.IsSuccess);
        Assert.Equal(PluginInstallFailureReason.NotCatalogOwned, result.FailureReason);
        Assert.True(Directory.Exists(InstallFolder));
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("..")]
    [InlineData("../escape")]
    [InlineData("..\\escape")]
    [InlineData("nested/folder")]
    [InlineData("nested\\folder")]
    [InlineData(".hidden")]
    [InlineData("plugin:stream")]
    public async Task Uninstall_RefusesUnsafeIds_WithoutTouchingTheFileSystem(string pluginId)
    {
        CreateCatalogInstall();
        var marker = Directory.CreateDirectory(Path.Combine(root, "outside")).FullName;
        var markerFile = Path.Combine(marker, "keep.txt");
        File.WriteAllText(markerFile, "keep");

        var result = await CreateService().UninstallAsync(pluginId);

        Assert.False(result.IsSuccess);
        Assert.Equal(PluginInstallFailureReason.InvalidPluginId, result.FailureReason);
        Assert.True(Directory.Exists(InstallFolder));
        Assert.True(File.Exists(markerFile));
    }

    [Fact]
    public void IsDirectChildOfPluginRoot_RejectsTheRootItselfAndEscapingPaths()
    {
        var layout = new PluginInstallLayout(PluginRoot, StagingRoot);

        Assert.True(layout.IsDirectChildOfPluginRoot(Path.Combine(PluginRoot, PluginId)));
        Assert.True(layout.IsDirectChildOfPluginRoot(Path.Combine(PluginRoot, PluginId) + Path.DirectorySeparatorChar));
        Assert.False(layout.IsDirectChildOfPluginRoot(PluginRoot));
        Assert.False(layout.IsDirectChildOfPluginRoot(Path.Combine(PluginRoot, "nested", PluginId)));
        Assert.False(layout.IsDirectChildOfPluginRoot(Path.Combine(root, "outside")));
        Assert.False(layout.IsDirectChildOfPluginRoot(Path.Combine(PluginRoot, "..", "outside")));
        Assert.False(layout.IsDirectChildOfPluginRoot(" "));
    }

    [Fact]
    public async Task Uninstall_DefersLockedFilesUntilStartup_AndKeepsTheReceiptForRetry()
    {
        if (!OperatingSystem.IsWindows())
        {
            // Unix allows deleting an open file, so the lock cannot be observed there.
            return;
        }

        CreateCatalogInstall();
        var assemblyPath = Path.Combine(InstallFolder, "Demo.dll");
        PluginInstallResult result;
        await using (var lockStream = new FileStream(assemblyPath, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            result = await CreateService().UninstallAsync(PluginId);

            Assert.True(result.IsSuccess, result.Message);
            Assert.Equal(PluginInstallOperationStatus.PendingRestart, result.Status);
            Assert.True(result.State.IsUninstallPending);
            Assert.True(Directory.Exists(InstallFolder));
            Assert.True(File.Exists(assemblyPath));
            Assert.True(File.Exists(Path.Combine(InstallFolder, PluginInstallLayout.ReceiptFileName)));
            Assert.Equal(PluginId, Assert.Single(CreateService().GetInstallStates()).Key);
        }

        var applied = Assert.Single(await CreateService().ApplyPendingAsync());

        Assert.True(applied.IsSuccess, applied.Message);
        Assert.Equal(PluginInstallOperationStatus.NotInstalled, applied.Status);
        Assert.False(Directory.Exists(InstallFolder));
        Assert.Empty(CreateService().GetInstallStates());
    }

    [Fact]
    public async Task Uninstall_DeletesOnlyTheRequestedPlugin()
    {
        CreateCatalogInstall();
        var other = Path.Combine(PluginRoot, ForeignPluginId);
        Directory.CreateDirectory(other);

        var result = await CreateService().UninstallAsync(PluginId);

        Assert.True(result.IsSuccess, result.Message);
        Assert.True(Directory.Exists(other));
        Assert.False(Directory.Exists(InstallFolder));
    }

    private void CreateCatalogInstall(string receiptPluginId = PluginId)
    {
        Directory.CreateDirectory(Path.Combine(InstallFolder, "lib", "net10.0"));
        File.WriteAllText(Path.Combine(InstallFolder, "Demo.dll"), "plugin");
        WriteReceipt(InstallFolder, receiptPluginId);
    }

    private void WriteReceipt(string installFolder, string receiptPluginId)
    {
        var receipt = CreateReceipt(receiptPluginId);
        File.WriteAllText(Path.Combine(installFolder, PluginInstallLayout.ReceiptFileName),
            JsonSerializer.Serialize(receipt, JsonOptions));
    }

    private static PluginInstallReceipt CreateReceipt(string receiptPluginId) => new()
    {
        PluginId = receiptPluginId,
        SourceUrl = "https://feed.test/v3/index.json",
        PackageId = PluginId,
        Version = "1.0.0",
        EntryAssemblyPath = "Demo.dll",
        EntryAssemblyName = "Demo",
        AssemblyVersion = "1.0.0.0",
        InstalledAt = DateTimeOffset.UnixEpoch
    };

    private string WritePendingOperation(string version, bool isUninstall = false)
    {
        var stagedPath = Path.Combine(StagingRoot, Guid.NewGuid().ToString("N"), "prepared");
        Directory.CreateDirectory(stagedPath);
        var operation = new PluginInstallOperation
        {
            PluginId = PluginId,
            Status = PluginInstallOperationStatus.PendingRestart,
            SourceUrl = "https://feed.test/v3/index.json",
            PackageId = PluginId,
            Version = version,
            PreviousVersion = "1.0.0",
            StagedAt = DateTimeOffset.UnixEpoch,
            StagedPath = stagedPath,
            EntryAssemblyPath = "Demo.dll",
            ClaimedPluginIds = [PluginId],
            IsUninstall = isUninstall,
            UninstallReceipt = isUninstall ? CreateReceipt(PluginId) : null
        };

        var pendingPath = Path.Combine(StagingRoot, "pending", PluginId + ".json");
        Directory.CreateDirectory(Path.GetDirectoryName(pendingPath)!);
        File.WriteAllText(pendingPath, JsonSerializer.Serialize(operation, JsonOptions));
        return pendingPath;
    }
}
