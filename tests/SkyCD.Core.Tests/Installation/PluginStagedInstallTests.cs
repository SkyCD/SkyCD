using AssembliesListFactory = SkyCD.Runtime.PluginMarketplace.Factories.AssembliesListFactory;
using NuGet.Versioning;
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Text.Json;
using System.Threading.Tasks;
using SkyCD.Database.CouchbaseLite;
using SkyCD.Database.CouchbaseLite.Repository;
using SkyCD.Plugin.Runtime.Factories;
using SkyCD.Plugin.Runtime.Hosting;
using SkyCD.Runtime.PluginMarketplace.Installation;
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.TestSupport;
using Xunit;

namespace SkyCD.Core.Tests.Installation;

/// <summary>
/// End-to-end staged install, update, rollback and crash-recovery tests. Packages come from an in-memory NuGet
/// feed, activation is applied by a fresh service instance (a simulated restart) and discovery is the real
/// assembly scan. The installer never loads or executes plugin code.
/// </summary>
public sealed class PluginStagedInstallTests : IDisposable
{
    // Declared by PluginIdAttribute in the Slice fixture assembly.
    private const string PluginId = "skycd.plugin.slip-slice";

    // The packaged assembly carries the same plugin id as the package, so the requested package id is the
    // plugin id itself.
    private const string PackageId = PluginId;

    private const string ForeignPackageId = "skycd.plugin.foreign-slice";

    private const string SliceAssemblyFile = "Slice.dll";

    private const string ForeignAssemblyFile = "ForeignSlice.dll";

    private static readonly Version SliceAssemblyVersion = new(2, 5, 0, 0);

    private static readonly NuGetVersion HostVersion = new(3, 5, 0);

    private static readonly string ReceiptFileName = PluginInstallLayout.ReceiptFileName;

    private static readonly string ContentFolder = Path.Combine("lib", PluginPackageFixtures.DefaultTargetFramework);

    private readonly TestWorkspace workspace = new();

    private readonly PluginPackageFixtures fixtures = new();

    private string root => workspace.Root;

    public void Dispose()
    {
        workspace.Dispose();
    }

    [Theory]
    [InlineData("", "1.0.0")]
    [InlineData(" xmlns=\"http://schemas.microsoft.com/packaging/2013/05/nuspec.xsd\"", "1.0.0.0+build.1")]
    [InlineData("", "invalid")]
    public async Task Install_ReadsNuGetManifestAndSelectsPackageNamedAssembly(string packageNamespace, string version)
    {
        using var buffer = new MemoryStream();
        using (var archive = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
        {
            PluginPackageFixtures.WriteEntry(archive, $"{PackageId}.nuspec",
                $"<package{packageNamespace}><metadata><id>{PackageId}</id><version>{version}</version></metadata></package>");
            PluginPackageFixtures.WriteEntry(archive, "lib/net10.0/Dependency.dll",
                File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "SkyCD.SDK.dll")));
            PluginPackageFixtures.WriteEntry(archive, $"lib/net10.0/{PackageId}.dll",
                File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, SliceAssemblyFile)));
        }

        var feed = new FakeNuGetFeed();
        feed.AddPackage(PackageId, "1.0.0", buffer.ToArray());
        var installer = CreateInstaller(feed);

        var result = await installer.StageInstallAsync(Request("1.0.0"));

        if (version == "invalid")
        {
            Assert.False(result.IsSuccess);
            Assert.Equal(PluginInstallFailureReason.ArchiveCorrupt, result.FailureReason);
        }
        else
        {
            Assert.True(result.IsSuccess, result.Message);
        }
    }

    [Fact]
    public async Task Install_IgnoresAnObstructedLegacyTemporaryMarker()
    {
        var feed = new FakeNuGetFeed();
        feed.AddPackage(PackageId, "1.0.0", Package(PluginId, "1.0.0"));
        var installer = CreateInstaller(feed);
        var pendingPath = installer.Layout.ResolvePendingPath(PluginId);
        Directory.CreateDirectory(pendingPath + ".tmp");

        var result = await installer.StageInstallAsync(Request("1.0.0"));

        Assert.True(result.IsSuccess, result.Message);
        Assert.True(File.Exists(pendingPath));
    }

    [Fact]
    public async Task Install_ReturnsStorageFailureAndCleansUpWhenPendingMarkerCannotBeWritten()
    {
        var feed = new FakeNuGetFeed();
        feed.AddPackage(PackageId, "1.0.0", Package(PluginId, "1.0.0"));
        var installer = CreateInstaller(feed);
        var pendingPath = installer.Layout.ResolvePendingPath(PluginId);
        Directory.CreateDirectory(pendingPath);

        var result = await installer.StageInstallAsync(Request("1.0.0"));

        Assert.False(result.IsSuccess);
        Assert.Equal(PluginInstallFailureReason.DestinationUnavailable, result.FailureReason);
        Assert.Empty(OperationStagingDirectories(installer));
        Assert.Empty(Directory.EnumerateFiles(Path.GetDirectoryName(pendingPath)!));

        Directory.Delete(pendingPath);
        var retry = await installer.StageInstallAsync(Request("1.0.0"));

        Assert.True(retry.IsSuccess, retry.Message);
    }

    [Fact]
    public async Task LiveInstall_IsDiscoverableImmediately_AndStagesReplacements()
    {
        var feed = new FakeNuGetFeed();
        feed.AddPackage(PackageId, "1.0.0", Package(PluginId, "1.0.0"));
        feed.AddPackage(PackageId, "2.0.0", Package(PluginId, "2.0.0"));
        var installer = CreateInstaller(feed);

        var installed = await installer.InstallFreshAsync(Request("1.0.0"));

        Assert.True(installed.IsSuccess, installed.Message);
        Assert.Equal(PluginInstallOperationStatus.Installed, installed.Status);
        Assert.Equal("1.0.0", installed.State.ActiveVersion);
        Assert.Contains(PluginId, DiscoverPluginIds());
        Assert.False(File.Exists(installer.Layout.ResolvePendingPath(PluginId)));

        var update = await installer.InstallFreshAsync(Request("2.0.0"));

        Assert.True(update.IsSuccess, update.Message);
        Assert.Equal(PluginInstallOperationStatus.PendingRestart, update.Status);
        Assert.Equal("1.0.0", InstalledMarker(installer));
    }

    [Fact]
    public async Task FreshInstall_StagesOutsideDiscovery_AndActivatesOnlyOnRestart()
    {
        var feed = new FakeNuGetFeed();
        feed.AddPackage(PackageId, "1.0.0", Package(PluginId, "1.0.0"));
        var installer = CreateInstaller(feed);

        var staged = await installer.StageInstallAsync(Request("1.0.0"));

        Assert.True(staged.IsSuccess, staged.Message);
        Assert.Equal(PluginInstallOperationStatus.PendingRestart, staged.Status);
        Assert.Equal(PluginId, staged.State.PluginId);
        Assert.Equal("1.0.0", staged.State.PendingVersion);
        Assert.Null(staged.State.ActiveVersion);
        Assert.True(staged.State.IsFreshInstall);
        Assert.True(staged.State.RestartRequired);
        Assert.Equal(1, feed.PackageRequests);
        Assert.DoesNotContain(PluginId, DiscoverPluginIds());
        Assert.False(Directory.Exists(installedFolder(installer)));

        var pendingPath = installer.Layout.ResolvePendingPath(PluginId);
        Assert.True(File.Exists(pendingPath));
        Assert.StartsWith(Path.Combine(installer.Layout.StagingRoot, "pending"), pendingPath);
        Assert.Single(OperationStagingDirectories(installer));

        // A restarted host applies pending operations before discovery.
        var restarted = CreateInstaller(new FakeNuGetFeed());
        var applied = Assert.Single(await restarted.ApplyPendingAsync());

        Assert.True(applied.IsSuccess, applied.Message);
        Assert.Equal(PluginInstallOperationStatus.Installed, applied.Status);
        Assert.Equal("1.0.0", applied.State.ActiveVersion);
        Assert.Equal(SliceAssemblyVersion, DiscoveredVersion(restarted));
        Assert.Equal("1.0.0", InstalledMarker(restarted));
        Assert.False(File.Exists(pendingPath));

        var receipt = ReadReceipt(restarted);
        Assert.Equal(PackageId, receipt.PackageId);
        Assert.Equal(FakeNuGetFeed.ServiceIndexUrl, receipt.SourceUrl);
        Assert.Equal("1.0.0", receipt.Version);
        Assert.Equal("SkyCD.Plugin.SlipSlice", receipt.EntryAssemblyName);
        Assert.Contains("2.5.0.0", receipt.AssemblyVersion);
        Assert.Equal(Path.Combine(ContentFolder, "Slice.dll").Replace('\\', '/'),
            receipt.EntryAssemblyPath.Replace('\\', '/'));
        Assert.True(File.Exists(Path.Combine(installedFolder(restarted), ContentFolder,
            "SkyCD.Plugin.SlipSlice.Private.dll")), "Bundled private dependencies are installed next to the entry assembly.");

        Assert.Empty(OperationStagingDirectories(restarted));
        Assert.Empty(await restarted.ApplyPendingAsync());
    }

    [Fact]
    public async Task Update_KeepsOldVersionActiveUntilRestart_AndRetainsPreviousVersionBackup()
    {
        var feed = new FakeNuGetFeed();
        var installer = CreateInstaller(feed);
        await InstallAndActivateAsync(feed, installer, "1.0.0");

        feed.AddPackage(PackageId, "2.0.0", Package(PluginId, "2.0.0"));
        var staged = await installer.StageInstallAsync(Request("2.0.0"));

        Assert.True(staged.IsSuccess, staged.Message);
        Assert.Equal(PluginInstallOperationStatus.PendingRestart, staged.Status);
        Assert.Equal("1.0.0", staged.State.ActiveVersion);
        Assert.Equal("2.0.0", staged.State.PendingVersion);
        Assert.False(staged.State.IsFreshInstall);
        Assert.Equal("1.0.0", ReadReceipt(installer).Version);
        Assert.Equal("1.0.0", InstalledMarker(installer));
        Assert.Equal(SliceAssemblyVersion, DiscoveredVersion(installer));

        var applied = Assert.Single(await CreateInstaller(feed).ApplyPendingAsync());

        Assert.True(applied.IsSuccess, applied.Message);
        Assert.Equal("2.0.0", applied.State.ActiveVersion);
        Assert.Equal("2.0.0", ReadReceipt(installer).Version);
        Assert.Equal("1.0.0", ReadReceipt(installer).PreviousVersion);
        Assert.Equal("2.0.0", InstalledMarker(installer));
        var active = Assert.Single(Discover(installer.Layout.PluginRoot), plugin => plugin.Id == PluginId);
        Assert.Equal(SliceAssemblyVersion, active.Version);
        Assert.Equal(Path.GetFullPath(Path.Combine(installer.Layout.ResolveInstallFolder(PluginId), ReadReceipt(installer).EntryAssemblyPath)),
            active.AssemblyLocation);
        var backup = Assert.Single(Directory.GetDirectories(installer.Layout.PluginRoot, $".backup-{PluginId}-*"));
        Assert.True(File.Exists(Path.Combine(backup, ReceiptFileName)), "The previous version stays recoverable.");

        var (activePluginId, activeState) = Assert.Single(CreateInstaller(feed).GetInstallStates());
        Assert.Equal(PluginId, activePluginId);
        Assert.Equal(PackageId, activeState.PackageId);
        Assert.Equal(PluginInstallOperationStatus.Installed, activeState.Status);
        Assert.Equal("2.0.0", activeState.ActiveVersion);
        Assert.Null(activeState.PendingVersion);
        Assert.Empty(OperationStagingDirectories(installer));
    }

    [Fact]
    public async Task FailedReplacement_OnRestart_KeepsPreviousVersionActiveAndReportsFailure()
    {
        var feed = new FakeNuGetFeed();
        var installer = CreateInstaller(feed);
        await InstallAndActivateAsync(feed, installer, "1.0.0");

        feed.AddPackage(PackageId, "2.0.0", Package(PluginId, "2.0.0"));
        Assert.True((await installer.StageInstallAsync(Request("2.0.0"))).IsSuccess);

        // Make the active folder unmovable: replacement must not proceed and the old version must stay active.
        using (BlockActiveFolderMove(installer))
        {
            var applied = Assert.Single(await CreateInstaller(feed).ApplyPendingAsync());

            Assert.False(applied.IsSuccess);
            Assert.Equal(PluginInstallFailureReason.DestinationUnavailable, applied.FailureReason);
        }

        Assert.Equal("1.0.0", ReadReceipt(installer).Version);
        Assert.Equal("1.0.0", InstalledMarker(installer));
        Assert.Equal(PluginInstallOperationStatus.Failed, installer.GetInstallState(PluginId).Status);
        Assert.Equal("2.0.0", installer.GetInstallState(PluginId).PendingVersion);
        Assert.Empty(OperationStagingDirectories(installer));
    }

    [Fact]
    public async Task FailedMoveAfterBackup_RestoresPreviousVersionAndReportsRollback()
    {
        var feed = new FakeNuGetFeed();
        var installer = CreateInstaller(feed);
        await InstallAndActivateAsync(feed, installer, "1.0.0");

        feed.AddPackage(PackageId, "2.0.0", Package(PluginId, "2.0.0"));
        Assert.True((await installer.StageInstallAsync(Request("2.0.0"))).IsSuccess);

        // Make the staged content unmovable: the backup move succeeds but the replacement cannot be placed.
        using (BlockStagedContentMove(installer))
        {
            var applied = Assert.Single(await CreateInstaller(feed).ApplyPendingAsync());

            Assert.False(applied.IsSuccess, applied.Message);
            Assert.Equal(PluginInstallFailureReason.DestinationUnavailable, applied.FailureReason);
        }

        Assert.Equal("1.0.0", ReadReceipt(installer).Version);
        Assert.Equal("1.0.0", InstalledMarker(installer));
        Assert.Equal(SliceAssemblyVersion, DiscoveredVersion(installer));
        Assert.Equal(PluginInstallOperationStatus.RolledBack, installer.GetInstallState(PluginId).Status);
        Assert.Empty(BackupDirectories(installer));

        // The staging copy could not be removed during the failed activation; the next startup cleans it.
        Assert.True(await installer.ApplyPendingAsync() is not null);
        Assert.Empty(OperationStagingDirectories(installer));
    }

    [Fact]
    public async Task InvalidContentAfterReplacement_RestoresPreviousVersionAndReportsFailure()
    {
        var feed = new FakeNuGetFeed();
        var installer = CreateInstaller(feed);
        await InstallAndActivateAsync(feed, installer, "1.0.0");
        var filesBefore = Directory.GetFiles(installedFolder(installer), "*", SearchOption.AllDirectories)
            .Select(path => Path.GetRelativePath(installedFolder(installer), path))
            .Order(StringComparer.Ordinal)
            .ToList();

        // The staged package is altered between restarts: its entry assembly no longer matches the marker.
        feed.AddPackage(PackageId, "2.0.0", Package(PluginId, "2.0.0"));
        Assert.True((await installer.StageInstallAsync(Request("2.0.0"))).IsSuccess);
        var pending = ReadPending(installer);
        File.WriteAllText(Path.Combine(pending.StagedPath!, "prepared", ContentFolder, "Slice.dll"), "tampered");

        var applied = Assert.Single(await CreateInstaller(feed).ApplyPendingAsync());

        Assert.False(applied.IsSuccess);
        Assert.Equal(PluginInstallFailureReason.InvalidPluginAssembly, applied.FailureReason);
        Assert.Equal("1.0.0", ReadReceipt(installer).Version);
        Assert.Equal("1.0.0", InstalledMarker(installer));
        Assert.Equal(filesBefore, Directory.GetFiles(installedFolder(installer), "*", SearchOption.AllDirectories)
            .Select(path => Path.GetRelativePath(installedFolder(installer), path))
            .Order(StringComparer.Ordinal));
        Assert.Equal(PluginInstallOperationStatus.Installed, installer.GetInstallState(PluginId).Status);
        Assert.Empty(BackupDirectories(installer));
        Assert.Empty(OperationStagingDirectories(installer));
    }

    [Theory]
    [InlineData("download-http-500", PluginInstallFailureReason.DownloadFailed)]
    [InlineData("download-connection-error", PluginInstallFailureReason.DownloadFailed)]
    [InlineData("download-interrupted", PluginInstallFailureReason.DownloadFailed)]
    [InlineData("corrupt-archive", PluginInstallFailureReason.ArchiveCorrupt)]
    [InlineData("gzip-not-zip", PluginInstallFailureReason.ArchiveCorrupt)]
    [InlineData("traversal", PluginInstallFailureReason.UnsafeArchivePath)]
    [InlineData("backslash-traversal", PluginInstallFailureReason.UnsafeArchivePath)]
    [InlineData("absolute-path", PluginInstallFailureReason.UnsafeArchivePath)]
    [InlineData("drive-qualified-path", PluginInstallFailureReason.UnsafeArchivePath)]
    [InlineData("control-character", PluginInstallFailureReason.UnsafeArchivePath)]
    [InlineData("duplicate-entry", PluginInstallFailureReason.UnsafeArchivePath)]
    [InlineData("nuspec-id", PluginInstallFailureReason.PackageIdentityMismatch)]
    [InlineData("nuspec-version", PluginInstallFailureReason.PackageIdentityMismatch)]
    [InlineData("incompatible-host", PluginInstallFailureReason.IncompatibleHostVersion)]
    [InlineData("identity-conflict-manual", PluginInstallFailureReason.IdentityConflict)]
    [InlineData("identity-conflict-foreign", PluginInstallFailureReason.IdentityConflict)]
    public async Task InvalidPackage_PreservesExistingState_ReportsReason_AndCleansStaging(string scenario,
        PluginInstallFailureReason expectedReason)
    {
        var feed = new FakeNuGetFeed();
        var installer = CreateInstaller(feed);
        string? protectedFile = null;
        switch (scenario)
        {
            case "identity-conflict-manual":
                // A manually installed plugin in the catalog folder has no receipt and must never be replaced.
                var manualFolder = installedFolder(installer);
                Directory.CreateDirectory(manualFolder);
                protectedFile = Path.Combine(manualFolder, "manual-plugin.dll");
                File.WriteAllText(protectedFile, "manually installed plugin");
                break;
            case "identity-conflict-foreign":
                await InstallForeignCatalogPluginAsync(feed, installer);
                protectedFile = Path.Combine(installer.Layout.ResolveInstallFolder(ForeignPackageId),
                    ReceiptFileName);
                break;
            default:
                await InstallAndActivateAsync(feed, installer, "1.0.0");
                break;
        }

        ArrangeScenario(feed, scenario);
        var staged = await installer.StageInstallAsync(Request("2.0.0"));

        Assert.False(staged.IsSuccess);
        Assert.Equal(expectedReason, staged.FailureReason);
        Assert.Equal(PluginInstallOperationStatus.Failed, staged.Status);
        Assert.False(string.IsNullOrWhiteSpace(staged.Message));

        if (scenario == "identity-conflict-foreign")
        {
            Assert.Equal("1.0.0", ReadReceipt(installer, ForeignPackageId).Version);
        }
        else if (scenario != "identity-conflict-manual")
        {
            Assert.Equal("1.0.0", ReadReceipt(installer).Version);
            Assert.Equal("1.0.0", InstalledMarker(installer));
        }

        Assert.Null(installer.GetInstallState(PluginId).PendingVersion);
        Assert.False(File.Exists(installer.Layout.ResolvePendingPath(PluginId)));
        Assert.Empty(OperationStagingDirectories(installer));
        Assert.Empty(BackupDirectories(installer));
        Assert.False(File.Exists(Path.Combine(root, "escaped.txt")));
        Assert.False(File.Exists(Path.Combine(root, "skycd-evil.dll")));
        if (protectedFile is not null)
        {
            Assert.True(File.Exists(protectedFile), "Existing plugin content must never be overwritten.");
        }
    }

    [Fact]
    public async Task RetryingTheSameOperation_IsIdempotent_AndDoesNotDownloadAgain()
    {
        var feed = new FakeNuGetFeed();
        feed.AddPackage(PackageId, "1.0.0", Package(PluginId, "1.0.0"));
        var installer = CreateInstaller(feed);

        var first = await installer.StageInstallAsync(Request("1.0.0"));
        var requestsAfterFirst = feed.PackageRequests;
        var second = await installer.StageInstallAsync(Request("1.0.0"));

        Assert.True(first.IsSuccess, first.Message);
        Assert.True(second.IsSuccess, second.Message);
        Assert.True(second.IsIdempotentRetry);
        Assert.Equal(requestsAfterFirst, feed.PackageRequests);
        Assert.Equal(first.State.PendingVersion, second.State.PendingVersion);
        Assert.Single(OperationStagingDirectories(installer));

        Assert.True(Assert.Single(await CreateInstaller(feed).ApplyPendingAsync()).IsSuccess);
        Assert.Equal("1.0.0", ReadReceipt(installer).Version);

        // Repeating an already installed request stages an update; a canceled retry does not duplicate state.
        Assert.True((await installer.CancelPendingAsync(PluginId)).IsSuccess);
    }

    [Fact]
    public async Task ConcurrentOperations_ForTheSamePlugin_AreSerialized()
    {
        var feed = new FakeNuGetFeed();
        feed.AddPackage(PackageId, "1.0.0", Package(PluginId, "1.0.0"));
        var installer = CreateInstaller(feed);

        var results = await Task.WhenAll(Enumerable.Range(0, 4)
            .Select(_ => Task.Run(() => installer.StageInstallAsync(Request("1.0.0")))));

        Assert.All(results, result => Assert.True(result.IsSuccess, result.Message));
        Assert.Single(results, result => !result.IsIdempotentRetry);
        Assert.Equal(3, results.Count(result => result.IsIdempotentRetry));
        Assert.All(results, result => Assert.Equal(PluginInstallOperationStatus.PendingRestart, result.Status));
        Assert.Single(OperationStagingDirectories(installer));
    }

    [Fact]
    public async Task ConcurrentOperations_ForDifferentPlugins_StageIndependently()
    {
        var feed = new FakeNuGetFeed();
        feed.AddPackage(PackageId, "1.0.0", Package(PluginId, "1.0.0"));
        feed.AddPackage(ForeignPackageId, "1.0.0", ForeignPackage("1.0.0"));
        var installer = CreateInstaller(feed);

        var results = await Task.WhenAll(
            installer.StageInstallAsync(Request("1.0.0")),
            installer.StageInstallAsync(new PluginPackageRequest(FakeNuGetFeed.ServiceIndexUrl,
                ForeignPackageId, "1.0.0")));

        Assert.All(results, result => Assert.True(result.IsSuccess, result.Message));
        Assert.Equal(PluginId, results[0].State.PluginId);
        Assert.Equal(ForeignPackageId, results[1].State.PluginId);
    }

    [Fact]
    public async Task Package_CannotWriteOutsideStagingOrInstallFolder()
    {
        var feed = new FakeNuGetFeed();
        var installer = CreateInstaller(feed);
        feed.AddPackage(PackageId, "2.0.0", fixtures.Build(fixtures.CreateFreshPlugin(PluginId, "2.0.0"),
            extraEntries: new Dictionary<string, byte[]>
            {
                ["lib/net10.0/../../../../escaped.txt"] = [1, 2, 3]
            }));

        var staged = await installer.StageInstallAsync(Request("2.0.0"));

        Assert.False(staged.IsSuccess);
        Assert.Equal(PluginInstallFailureReason.UnsafeArchivePath, staged.FailureReason);
        Assert.False(File.Exists(Path.Combine(root, "escaped.txt")));
        Assert.False(Directory.Exists(installedFolder(installer)));
        Assert.Empty(OperationStagingDirectories(installer));
    }

    [Fact]
    public async Task InterruptedDownload_IsCleaned_AndLeftoverStagingIsRemovedByNextOperation()
    {
        var feed = new FakeNuGetFeed();
        feed.AddPackage(PackageId, "1.0.0", Package(PluginId, "1.0.0"));
        var installer = CreateInstaller(feed);

        feed.DownloadStatus = HttpStatusCode.InternalServerError;
        var failed = await installer.StageInstallAsync(Request("1.0.0"));
        Assert.False(failed.IsSuccess);
        Assert.Equal(PluginInstallFailureReason.DownloadFailed, failed.FailureReason);
        Assert.Empty(OperationStagingDirectories(installer));

        // Leftover from a crashed process: removed by the next operation instead of accumulating.
        var orphan = Path.Combine(installer.Layout.StagingRoot, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(orphan);
        File.WriteAllText(Path.Combine(orphan, "package.nupkg"), "partial");

        feed.DownloadStatus = HttpStatusCode.OK;
        var staged = await installer.StageInstallAsync(Request("1.0.0"));

        Assert.True(staged.IsSuccess, staged.Message);
        Assert.False(Directory.Exists(orphan));
    }

    [Fact]
    public async Task CancelPending_DiscardsStagedOperation_WithoutTouchingActiveVersion()
    {
        var feed = new FakeNuGetFeed();
        var installer = CreateInstaller(feed);
        await InstallAndActivateAsync(feed, installer, "1.0.0");
        feed.AddPackage(PackageId, "2.0.0", Package(PluginId, "2.0.0"));
        Assert.True((await installer.StageInstallAsync(Request("2.0.0"))).IsSuccess);

        var cancelled = await installer.CancelPendingAsync(PluginId);

        Assert.True(cancelled.IsSuccess);
        Assert.Equal(PluginInstallOperationStatus.Cancelled, cancelled.Status);
        Assert.False(File.Exists(installer.Layout.ResolvePendingPath(PluginId)));
        Assert.Empty(OperationStagingDirectories(installer));
        Assert.Equal("1.0.0", ReadReceipt(installer).Version);
        Assert.Empty(await installer.ApplyPendingAsync());
    }

    [Fact]
    public async Task CrashAfterContentMovedIntoPlace_CompletesInstallOnNextStartup()
    {
        var feed = new FakeNuGetFeed();
        feed.AddPackage(PackageId, "1.0.0", Package(PluginId, "1.0.0"));
        var installer = CreateInstaller(feed);
        Assert.True((await installer.StageInstallAsync(Request("1.0.0"))).IsSuccess);

        // Simulate a crash between the folder move and the receipt write.
        var pending = ReadPending(installer);
        var installFolder = installedFolder(installer);
        Directory.CreateDirectory(Path.GetDirectoryName(installFolder)!);
        Directory.Move(Path.Combine(pending.StagedPath!, "prepared"), installFolder);

        var applied = Assert.Single(await CreateInstaller(feed).ApplyPendingAsync());

        Assert.True(applied.IsSuccess, applied.Message);
        Assert.Equal("1.0.0", ReadReceipt(installer).Version);
        Assert.Equal("1.0.0", InstalledMarker(installer));
        Assert.Equal(SliceAssemblyVersion, DiscoveredVersion(installer));
        Assert.False(File.Exists(installer.Layout.ResolvePendingPath(PluginId)));
        Assert.Empty(OperationStagingDirectories(installer));
    }

    [Fact]
    public async Task CrashBetweenFolderMoves_CompletesInstallOnNextStartup()
    {
        var feed = new FakeNuGetFeed();
        feed.AddPackage(PackageId, "1.0.0", Package(PluginId, "1.0.0"));
        var installer = CreateInstaller(feed);
        Assert.True((await installer.StageInstallAsync(Request("1.0.0"))).IsSuccess);

        // Simulate a crash after the staged content was renamed into the plugin root but before it was placed.
        var pending = ReadPending(installer);
        var installFolder = installedFolder(installer);
        Directory.CreateDirectory(installer.Layout.PluginRoot);
        var transientFolder = Path.Combine(installer.Layout.PluginRoot, $".replace-{PluginId}-{Guid.NewGuid():N}");
        Directory.Move(Path.Combine(pending.StagedPath!, "prepared"), transientFolder);

        var applied = Assert.Single(await CreateInstaller(feed).ApplyPendingAsync());

        Assert.True(applied.IsSuccess, applied.Message);
        Assert.Equal("1.0.0", ReadReceipt(installer).Version);
        Assert.Equal("1.0.0", InstalledMarker(installer));
        Assert.True(Directory.Exists(installFolder));
        Assert.False(Directory.Exists(transientFolder));
    }

    [Fact]
    public async Task StartupWithHostAbovePendingMaximum_KeepsExistingVersionAndReportsIncompatibility()
    {
        var feed = new FakeNuGetFeed();
        var installer = CreateInstaller(feed);
        await InstallAndActivateAsync(feed, installer, "1.0.0");
        feed.AddPackage(PackageId, "2.0.0", Package(PluginId, "2.0.0"));
        Assert.True((await installer.StageInstallAsync(Request("2.0.0"))).IsSuccess);

        var newerHost = new PluginInstallService(installer.Layout, new NuGetVersion(10, 0, 0),
            new TestLogger<PluginInstallService>(), feed,
            runtimeOptions: PluginRuntimeProfile.Options);
        var applied = Assert.Single(await newerHost.ApplyPendingAsync());

        Assert.False(applied.IsSuccess);
        Assert.Equal(PluginInstallFailureReason.IncompatibleHostVersion, applied.FailureReason);
        Assert.Equal("1.0.0", ReadReceipt(installer).Version);
        Assert.Equal("1.0.0", InstalledMarker(installer));
        Assert.Equal(SliceAssemblyVersion, DiscoveredVersion(installer));
        Assert.Empty(OperationStagingDirectories(installer));
    }

    [Fact]
    public async Task RegistrationOnlyFeed_StagesPackageContentFromAnExternalPageAndRedirect()
    {
        var feed = new FakeNuGetFeed();
        var installer = CreateInstaller(feed);
        var id = PackageId.ToLowerInvariant();
        var path = $"{id}/1.0.0/{id}.1.0.0.nupkg";
        var asset = new Uri("https://releases.test/download/v1.0.0/package.nupkg");
        var storage = new Uri($"https://assets.test/{path}");
        feed.AddPackage(PackageId, "1.0.0", Package(PluginId, "1.0.0"));
        feed.Documents.Add(new Uri(FakeNuGetFeed.ServiceIndexUrl), """
            { "resources": [{ "@id": "https://feed.test/registration/", "@type": "RegistrationsBaseUrl/3.6.0" }] }
            """);
        var index = new Uri($"https://feed.test/registration/{id}/index.json");
        var page = new Uri($"https://feed.test/registration/{id}/page.json");
        feed.Documents.Add(index, $$"""
            { "items": [{ "@id": "{{page}}" }] }
            """);
        feed.Documents.Add(page, $$"""
            { "items": [{ "catalogEntry": { "id": "{{PackageId}}", "version": "1.0.0" }, "packageContent": "{{asset}}" }] }
            """);
        feed.Redirects.Add(asset, storage);

        var result = await installer.StageInstallAsync(Request("1.0.0"));

        Assert.True(result.IsSuccess);
        Assert.Equal([new Uri(FakeNuGetFeed.ServiceIndexUrl), index, page, asset, storage], feed.RequestedUris);
    }

    [Fact]
    public async Task PackageRedirects_FollowRelativeAndCrossOriginHttpsLocations()
    {
        var feed = new FakeNuGetFeed();
        var installer = CreateInstaller(feed);
        feed.AddPackage(PackageId, "1.0.0", Package(PluginId, "1.0.0"));
        var id = PackageId.ToLowerInvariant();
        var path = $"{id}/1.0.0/{id}.1.0.0.nupkg";
        var packageUri = new Uri(FakeNuGetFeed.PackageBaseAddress, path);
        var relative = new Uri("/redirect", UriKind.Relative);
        var asset = new Uri($"https://assets.test/{path}");
        var serviceIndex = new Uri(FakeNuGetFeed.ServiceIndexUrl);
        var initialIndex = new Uri("https://publisher.test/nuget");
        feed.Redirects.Add(initialIndex, serviceIndex);
        feed.Redirects.Add(packageUri, relative);
        feed.Redirects.Add(new Uri(packageUri, relative), asset);

        var result = await installer.StageInstallAsync(
            new PluginPackageRequest(initialIndex.AbsoluteUri, PackageId, "1.0.0"));

        Assert.True(result.IsSuccess);
        Assert.Equal([initialIndex, serviceIndex, packageUri, new Uri(packageUri, relative), asset], feed.RequestedUris);
    }

    [Theory]
    [InlineData("http://assets.test/package.nupkg")]
    [InlineData("https://user@assets.test/package.nupkg")]
    [InlineData(null)]
    public async Task InvalidPackageRedirect_DoesNotSendASecondRequest(string? target)
    {
        var feed = new FakeNuGetFeed();
        var installer = CreateInstaller(feed);
        var id = PackageId.ToLowerInvariant();
        var packageUri = new Uri(FakeNuGetFeed.PackageBaseAddress, $"{id}/1.0.0/{id}.1.0.0.nupkg");
        feed.Redirects.Add(packageUri, target is null ? null : new Uri(target));

        var result = await installer.StageInstallAsync(Request("1.0.0"));

        Assert.Equal(PluginInstallFailureReason.DownloadFailed, result.FailureReason);
        Assert.Equal([new Uri(FakeNuGetFeed.ServiceIndexUrl), packageUri], feed.RequestedUris);
    }

    [Fact]
    public async Task PackageRedirectLoop_StopsAfterFiveRedirects()
    {
        var feed = new FakeNuGetFeed();
        var installer = CreateInstaller(feed);
        var id = PackageId.ToLowerInvariant();
        var packageUri = new Uri(FakeNuGetFeed.PackageBaseAddress, $"{id}/1.0.0/{id}.1.0.0.nupkg");
        feed.Redirects.Add(packageUri, packageUri);

        var result = await installer.StageInstallAsync(Request("1.0.0"));

        Assert.Equal(PluginInstallFailureReason.DownloadFailed, result.FailureReason);
        Assert.Equal(6, feed.RequestedUris.Count(uri => uri == packageUri));
    }

    [Fact]
    public async Task InsecureServiceIndex_FailsWithFeedReason_AndNeverDownloads()
    {
        var feed = new FakeNuGetFeed();
        var installer = CreateInstaller(feed);

        var insecure = await installer.StageInstallAsync(
            new PluginPackageRequest("http://feed.test/v3/index.json", PackageId, "1.0.0"));

        Assert.False(insecure.IsSuccess);
        Assert.Equal(PluginInstallFailureReason.FeedUnavailable, insecure.FailureReason);
        Assert.Equal(0, feed.PackageRequests);
    }

    [Fact]
    public async Task StagingRoot_NestedInPluginRoot_IsRejectedByTheInstaller()
    {
        var feed = new FakeNuGetFeed();
        var service = new PluginInstallService(
            new PluginInstallLayout(Path.Combine(root, "plugins"), Path.Combine(root, "plugins", "staging")),
            HostVersion, new TestLogger<PluginInstallService>(), feed,
            runtimeOptions: PluginRuntimeProfile.Options);

        await Assert.ThrowsAsync<ArgumentException>(() => service.StageInstallAsync(Request("1.0.0")));
        await Assert.ThrowsAsync<ArgumentException>(() => service.ApplyPendingAsync());
        Assert.Equal(0, feed.PackageRequests);
    }

    [Fact]
    public void PackageIdentity_OrdersVersionsWithNuGetSemantics()
    {
        Assert.True(PackageIdentity.CompareVersions("1.0.0", "1.0.0.0") == 0);
        Assert.True(PackageIdentity.CompareVersions("1.0.0-beta", "1.0.0") < 0);
        Assert.True(PackageIdentity.CompareVersions("1.0.0-alpha.2", "1.0.0-alpha.10") < 0);
        Assert.True(PackageIdentity.CompareVersions("1.2.0", "1.10.0") < 0);
        Assert.True(PackageIdentity.IsExactVersion("2.0.0-rc.1"));
        Assert.False(PackageIdentity.IsExactVersion("1.*"));
        Assert.False(PackageIdentity.IsExactVersion("[1.0.0,2.0.0)"));
        Assert.Equal("1.0.0", PackageIdentity.Normalize(" 1.0.0+build.5 "));
    }

    private byte[] Package(string pluginId, string version, string assemblyFile = SliceAssemblyFile) =>
        fixtures.Build(fixtures.CreateFreshPlugin(pluginId, version, assemblyFile));

    private byte[] ForeignPackage(string version) => fixtures.Build(
        new PluginFixture(ForeignPackageId, version, ForeignAssemblyFile, "SkyCD.Plugin.ForeignSlice.dll"));

    private void ArrangeScenario(FakeNuGetFeed feed, string scenario)
    {
        var fixture = fixtures.CreateFreshPlugin(PluginId, "2.0.0");
        feed.AddPackage(PackageId, "2.0.0", fixtures.Build(fixture));
        switch (scenario)
        {
            case "download-http-500":
                feed.DownloadStatus = HttpStatusCode.InternalServerError;
                break;
            case "download-connection-error":
                feed.DownloadThrowsConnectionError = true;
                break;
            case "download-interrupted":
                feed.DownloadOverride = fixtures.Build(fixture);
                feed.TruncatedLength = feed.DownloadOverride.Length / 2;
                break;
            case "corrupt-archive":
                feed.DownloadOverride = [0x50, 0x4B, 0x03, 0x04, 0x00, 0x01, 0x02, 0x03];
                break;
            case "gzip-not-zip":
                feed.DownloadOverride = fixtures.BuildTarGz(PluginId, "2.0.0");
                break;
            case "traversal":
                feed.DownloadOverride = fixtures.Build(fixture, extraEntries: new Dictionary<string, byte[]>
                {
                    ["lib/net10.0/../../../../escaped.txt"] = [0x4D, 0x5A]
                });
                break;
            case "backslash-traversal":
                feed.DownloadOverride = fixtures.Build(fixture, mutate: archive =>
                    PluginPackageFixtures.WriteEntry(archive, @"lib\net10.0\..\..\skycd-evil.dll", [0x4D, 0x5A]));
                break;
            case "absolute-path":
                feed.DownloadOverride = fixtures.Build(fixture, mutate: archive =>
                    PluginPackageFixtures.WriteEntry(archive, "/skycd-evil.dll", [0x4D, 0x5A]));
                break;
            case "drive-qualified-path":
                feed.DownloadOverride = fixtures.Build(fixture, mutate: archive =>
                    PluginPackageFixtures.WriteEntry(archive, "C:/skycd-evil.dll", [0x4D, 0x5A]));
                break;
            case "control-character":
                feed.DownloadOverride = fixtures.Build(fixture, mutate: archive =>
                    PluginPackageFixtures.WriteEntry(archive, "lib/net10.0/evil\u0001.dll", [0x4D, 0x5A]));
                break;
            case "duplicate-entry":
                feed.DownloadOverride = fixtures.Build(fixture, mutate: archive =>
                    PluginPackageFixtures.WriteEntry(archive, "lib/net10.0/SkyCD.Plugin.SlipSlice.Private.dll",
                        [0x4D, 0x5A]));
                break;
            case "nuspec-id":
                feed.DownloadOverride = fixtures.Build(fixture, nuspecId: "skycd.plugin.other");
                break;
            case "nuspec-version":
                feed.DownloadOverride = fixtures.Build(fixture, nuspecVersion: "3.0.0");
                break;
            case "incompatible-host":
                // The test assembly declares a maximum host version of 3.0.0, below the simulated 3.5.0 host.
                feed.DownloadOverride = fixtures.Build(
                    new PluginFixture(PackageId, "2.0.0", "SkyCD.Core.Tests.dll",
                        "SkyCD.Core.Tests.dll"));
                break;
            case "identity-conflict-manual":
                feed.DownloadOverride = fixtures.Build(fixture);
                break;
            case "identity-conflict-foreign":
                // A different catalog plugin exists under the foreign package id: a slice package whose entry
                // declares that identity may not take it over, and the other plugin's install stays untouched.
                feed.DownloadOverride = fixtures.Build(
                    new PluginFixture(PackageId, "2.0.0", ForeignAssemblyFile, "SkyCD.Plugin.ForeignSlice.dll"));
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(scenario), scenario, "Unknown scenario.");
        }
    }

    private PluginInstallService CreateInstaller(FakeNuGetFeed feed) => new(
        new PluginInstallLayout(Path.Combine(root, "plugins"), Path.Combine(root, "staging", HostVersion.ToString())),
        HostVersion,
        new TestLogger<PluginInstallService>(),
        feed,
        runtimeOptions: PluginRuntimeProfile.Options);

    private static PluginPackageRequest Request(string version) =>
        new(FakeNuGetFeed.ServiceIndexUrl, PackageId, version);

    private async Task InstallAndActivateAsync(FakeNuGetFeed feed, PluginInstallService installer, string version)
    {
        feed.AddPackage(PackageId, version, Package(PluginId, version));
        var staged = await installer.StageInstallAsync(Request(version));
        Assert.True(staged.IsSuccess, staged.Message);
        var applied = Assert.Single(await installer.ApplyPendingAsync());
        Assert.True(applied.IsSuccess, applied.Message);
    }

    private async Task InstallForeignCatalogPluginAsync(FakeNuGetFeed feed, PluginInstallService installer)
    {
        feed.AddPackage(ForeignPackageId, "1.0.0", ForeignPackage("1.0.0"));
        var staged = await installer.StageInstallAsync(new PluginPackageRequest(FakeNuGetFeed.ServiceIndexUrl,
            ForeignPackageId, "1.0.0"));
        Assert.True(staged.IsSuccess, staged.Message);
        Assert.Equal(ForeignPackageId, staged.State.PluginId);
        Assert.True(Assert.Single(await installer.ApplyPendingAsync()).IsSuccess);
    }

    private IReadOnlyCollection<string> DiscoverPluginIds() => DiscoverPluginIds(Path.Combine(root, "plugins"));

    private Version? DiscoveredVersion(PluginInstallService installer) =>
        Discover(installer.Layout.PluginRoot).FirstOrDefault(plugin => plugin.Id == PluginId)?.Version;

    private IReadOnlyCollection<string> DiscoverPluginIds(string pluginRoot) =>
        Discover(pluginRoot).Select(plugin => plugin.Id).ToList();

    private IReadOnlyList<SkyCD.Plugin.Runtime.Discovery.DiscoveredPlugin> Discover(string pluginRoot)
    {
        var databaseManager = new DatabaseManager();
        var directory = workspace.CreateDirectory(Path.Combine("plugin-discovery-db",
            Guid.NewGuid().ToString("N")));
        databaseManager.Connect("default", directory);
        var repositoryManager = new RepositoryManager(databaseManager);
        var pluginManager = new PluginManager(new TestLogger<PluginManager>(),
            new AssembliesListFactory(new TestLogger<AssembliesListFactory>(), PluginRuntimeProfile.Options),
            new DiscoveredPluginFactory(),
            (IRepository<SkyCD.Plugin.Runtime.Documents.PluginDocument>)repositoryManager
                .For<SkyCD.Plugin.Runtime.Documents.PluginDocument>());
        pluginManager.Discover(pluginRoot, HostVersion);
        return pluginManager.Plugins.ToList();
    }

    private static PluginInstallReceipt ReadReceipt(PluginInstallService installer, string? pluginId = null)
    {
        var folder = installer.Layout.ResolveInstallFolder(pluginId ?? PluginId);
        return JsonSerializer.Deserialize<PluginInstallReceipt>(
            File.ReadAllText(Path.Combine(folder, ReceiptFileName)),
            new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
    }

    private static PluginInstallOperation ReadPending(PluginInstallService installer) =>
        JsonSerializer.Deserialize<PluginInstallOperation>(
            File.ReadAllText(installer.Layout.ResolvePendingPath(PluginId)),
            new JsonSerializerOptions(JsonSerializerDefaults.Web))!;

    // Windows refuses to rename a folder holding an open FileShare.None handle; Unix ignores share modes,
    // so the containing directory is denied writes instead. Both failures surface as an I/O error.
    private static IDisposable BlockActiveFolderMove(PluginInstallService installer)
    {
        if (!OperatingSystem.IsWindows())
        {
            return DenyDirectoryWrites(installer.Layout.PluginRoot);
        }

        var activeAssembly = Path.Combine(installedFolder(installer), ContentFolder, "Slice.dll");
        Assert.True(File.Exists(activeAssembly));
        return new FileStream(activeAssembly, FileMode.Open, FileAccess.Read, FileShare.None);
    }

    private static IDisposable BlockStagedContentMove(PluginInstallService installer)
    {
        var pending = ReadPending(installer);
        if (!OperatingSystem.IsWindows())
        {
            Assert.True(Directory.Exists(Path.Combine(pending.StagedPath!, "prepared")));
            return DenyDirectoryWrites(pending.StagedPath!);
        }

        var stagedDependency = Path.Combine(pending.StagedPath!, "prepared", ContentFolder,
            "SkyCD.Plugin.SlipSlice.Private.dll");
        Assert.True(File.Exists(stagedDependency));
        return new FileStream(stagedDependency, FileMode.Open, FileAccess.Read, FileShare.None);
    }

    private static IDisposable DenyDirectoryWrites(string directory)
    {
        if (OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException("Unix permissions are the non-Windows failure injection.");
        }

        var original = File.GetUnixFileMode(directory);
        File.SetUnixFileMode(directory, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        return new RestoreDirectoryMode(directory, original);
    }

    private sealed class RestoreDirectoryMode(string directory, UnixFileMode mode) : IDisposable
    {
        public void Dispose()
        {
            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(directory, mode);
            }
        }
    }

    private static string InstalledMarker(PluginInstallService installer) =>
        File.ReadAllText(Path.Combine(installedFolder(installer), ContentFolder, "package-version.txt"));

    private static string installedFolder(PluginInstallService installer) =>
        installer.Layout.ResolveInstallFolder(PluginId);

    private static List<string> OperationStagingDirectories(PluginInstallService installer)
    {
        if (!Directory.Exists(installer.Layout.StagingRoot))
        {
            return [];
        }

        return Directory.GetDirectories(installer.Layout.StagingRoot)
            .Where(directory => !directory.EndsWith("pending", StringComparison.OrdinalIgnoreCase))
            .ToList();
    }

    private static List<string> BackupDirectories(PluginInstallService installer)
    {
        if (!Directory.Exists(installer.Layout.PluginRoot))
        {
            return [];
        }

        return Directory.GetDirectories(installer.Layout.PluginRoot, ".backup-*").ToList();
    }
}
