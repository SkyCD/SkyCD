using System;
using System.IO;
using SkyCD.App.Plugins;
using SkyCD.Runtime.PluginMarketplace.Installation;
using SkyCD.TestSupport;
using Xunit;

namespace SkyCD.App.Tests;

/// <summary>
/// The planner only ever deletes files it can attribute to the removed plugin: a dedicated folder is deleted
/// whole, a shared or nested folder loses just the entry assembly, and files that may belong elsewhere stay.
/// </summary>
public sealed class ExternalPluginRemovalPlannerTests : IDisposable
{
    private const string PluginId = "skycd.plugin.abemeda";

    private readonly TestWorkspace workspace = new();

    private string PluginRoot => Path.Combine(workspace.Root, "plugins");

    public void Dispose() => workspace.Dispose();

    private string CreateFolder(string relativePath, params string[] files)
    {
        var folder = Path.Combine(PluginRoot, relativePath);
        Directory.CreateDirectory(folder);
        foreach (var file in files)
        {
            File.WriteAllText(Path.Combine(folder, file), "plugin");
        }

        return folder;
    }

    private string[] Roots => [PluginRoot];

    [Fact]
    public void DedicatedFolderBelowTheRoot_IsDeletedWhole()
    {
        var folder = CreateFolder("abeMeda", "Abe.dll");

        var plan = ExternalPluginRemovalPlanner.Plan(PluginId, Path.Combine(folder, "Abe.dll"), folder, Roots,
            [], []);

        Assert.Equal(ExternalPluginRemovalPlanKind.DeleteFolder, plan.Kind);
        Assert.Equal(folder, plan.Folder);
        Assert.Equal(ExternalPluginRemovalPlanReason.None, plan.Reason);
    }

    [Fact]
    public void NestedFolder_DeletesOnlyTheEntryAssembly()
    {
        var folder = CreateFolder(Path.Combine("vendor", "abeMeda"), "Abe.dll", "shared.dll");

        var plan = ExternalPluginRemovalPlanner.Plan(PluginId, Path.Combine(folder, "Abe.dll"), folder, Roots,
            [], []);

        Assert.Equal(ExternalPluginRemovalPlanKind.DeleteAssembly, plan.Kind);
        Assert.Equal(ExternalPluginRemovalPlanReason.UnsupportedLocation, plan.Reason);
    }

    [Fact]
    public void FolderHoldingAnotherPluginFile_DeletesOnlyTheEntryAssembly()
    {
        var folder = CreateFolder("abeMeda", "Abe.dll", "Other.dll");

        var plan = ExternalPluginRemovalPlanner.Plan(PluginId, Path.Combine(folder, "Abe.dll"), folder, Roots,
            ["Other.dll"], []);

        Assert.Equal(ExternalPluginRemovalPlanKind.DeleteAssembly, plan.Kind);
        Assert.Equal(ExternalPluginRemovalPlanReason.SharedFiles, plan.Reason);
    }

    [Fact]
    public void FolderHoldingAnotherDiscoveredPlugin_KeepsAllFilesWhenTheEntryIsUnknown()
    {
        var folder = CreateFolder("abeMeda", "Other.dll");
        var otherLocation = Path.Combine(folder, "Other.dll");

        var plan = ExternalPluginRemovalPlanner.Plan(PluginId, null, folder, Roots, [], [otherLocation]);

        Assert.Equal(ExternalPluginRemovalPlanKind.KeepFiles, plan.Kind);
        Assert.Equal(ExternalPluginRemovalPlanReason.SharedFiles, plan.Reason);
    }

    [Fact]
    public void RecordedFolderWinsOverAFolderNameMatch()
    {
        var recorded = CreateFolder("AbeMeda Catalog", "Abe.dll");
        CreateFolder(PluginId, "Abe.dll");

        var plan = ExternalPluginRemovalPlanner.Plan(PluginId, Path.Combine(recorded, "Abe.dll"), recorded,
            Roots, [], []);

        Assert.Equal(ExternalPluginRemovalPlanKind.DeleteFolder, plan.Kind);
        Assert.Equal(recorded, plan.Folder);
    }

    [Fact]
    public void MissingRecordedFolder_FindsMovedFilesByAssemblyName()
    {
        var moved = CreateFolder("moved", "Abe.dll");

        var plan = ExternalPluginRemovalPlanner.Plan(PluginId, Path.Combine(PluginRoot, "gone", "Abe.dll"),
            Path.Combine(PluginRoot, "gone"), Roots, [], []);

        Assert.Equal(ExternalPluginRemovalPlanKind.DeleteFolder, plan.Kind);
        Assert.Equal(moved, plan.Folder);
    }

    [Fact]
    public void MissingFiles_RemoveOnlyTheRegistration()
    {
        var plan = ExternalPluginRemovalPlanner.Plan(PluginId, Path.Combine(PluginRoot, "gone", "Abe.dll"),
            Path.Combine(PluginRoot, "gone"), Roots, [], []);

        Assert.Equal(ExternalPluginRemovalPlanKind.RemoveRegistration, plan.Kind);
        Assert.Equal(ExternalPluginRemovalPlanReason.MissingFiles, plan.Reason);
    }

    [Fact]
    public void AssemblyNameInTwoFolders_KeepsFilesBecauseTheTargetIsAmbiguous()
    {
        CreateFolder("first", "Abe.dll");
        CreateFolder("second", "Abe.dll");

        var plan = ExternalPluginRemovalPlanner.Plan(PluginId, Path.Combine(PluginRoot, "gone", "Abe.dll"),
            Path.Combine(PluginRoot, "gone"), Roots, [], []);

        Assert.Equal(ExternalPluginRemovalPlanKind.KeepFiles, plan.Kind);
        Assert.Equal(ExternalPluginRemovalPlanReason.MultipleLocations, plan.Reason);
    }

    [Fact]
    public void CatalogReceipt_KeepsTheFiles()
    {
        var folder = CreateFolder("abeMeda", "Abe.dll");
        File.WriteAllText(Path.Combine(folder, PluginInstallLayout.ReceiptFileName), "{}");

        var plan = ExternalPluginRemovalPlanner.Plan(PluginId, Path.Combine(folder, "Abe.dll"), folder, Roots,
            [], []);

        Assert.Equal(ExternalPluginRemovalPlanKind.KeepFiles, plan.Kind);
        Assert.Equal(ExternalPluginRemovalPlanReason.CatalogOwned, plan.Reason);
    }

    [Fact]
    public void FolderOutsideTheRoots_IsNeverDeleted()
    {
        var folder = Path.Combine(workspace.Root, "bundled");
        Directory.CreateDirectory(folder);
        var assemblyPath = Path.Combine(folder, "Abe.dll");
        File.WriteAllText(assemblyPath, "plugin");

        var plan = ExternalPluginRemovalPlanner.Plan(PluginId, assemblyPath, folder, Roots, [], []);

        Assert.Equal(ExternalPluginRemovalPlanKind.KeepFiles, plan.Kind);
        Assert.Equal(ExternalPluginRemovalPlanReason.UnsupportedLocation, plan.Reason);
    }

    [Fact]
    public void TransientFolders_AreIgnoredByTheSearch()
    {
        CreateFolder(Path.Combine($".backup-{PluginId}-1", "Abe.dll"));

        var plan = ExternalPluginRemovalPlanner.Plan(PluginId, Path.Combine(PluginRoot, "gone", "Abe.dll"),
            Path.Combine(PluginRoot, "gone"), Roots, [], []);

        Assert.Equal(ExternalPluginRemovalPlanKind.RemoveRegistration, plan.Kind);
        Assert.Equal(ExternalPluginRemovalPlanReason.MissingFiles, plan.Reason);
    }
}
