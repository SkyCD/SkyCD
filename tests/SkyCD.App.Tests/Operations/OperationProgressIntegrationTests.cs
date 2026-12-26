using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SkyCD.Documents.Enum;
using SkyCD.Presentation.Operations;
using SkyCD.Presentation.Scanning;
using SkyCD.Presentation.ViewModels;
using SkyCD.TestSupport;
using Xunit;

namespace SkyCD.App.Tests;

public sealed class OperationProgressIntegrationTests : IDisposable
{
    private readonly TestWorkspace workspace = new();

    private string testDirectory => workspace.Root;

    public void Dispose()
    {
        workspace.Dispose();
    }

    [Fact]
    public void FolderScan_ReportsStructuredEventsAndMultiStageProgress()
    {
        // Setup folder tree
        var subDir = Path.Combine(testDirectory, "SubFolder");
        Directory.CreateDirectory(subDir);
        File.WriteAllText(Path.Combine(testDirectory, "file1.txt"), "hello");
        File.WriteAllText(Path.Combine(subDir, "file2.txt"), "world");

        var progressVm = new AddingProgressDialogViewModel();
        var scanner = new FolderCatalogScanner();
        var options = new FolderScanOptions(
            FolderPath: testDirectory,
            MediaName: "TestProgress",
            TargetParentId: null,
            RootType: CatalogDocumentType.Folder,
            IncludeSubfolders: true,
            IncludeExtendedInfo: true);

        var docs = scanner.Scan(options, progressVm);

        Assert.Equal(4, docs.Count); // root, file1, SubFolder, file2
        Assert.True(progressVm.TotalLoggedCount > 0);
        Assert.True(progressVm.ProcessedCount >= 2);
        Assert.Equal(100.0, progressVm.OverallProgressValue);
        Assert.False(progressVm.IsOverallIndeterminate);

        var logText = progressVm.GetFullLogText();
        Assert.Contains("Reading source folder...", logText);
        Assert.Contains("file1.txt", logText);
        Assert.Contains("Scanning complete", logText);
    }

    [Fact]
    public void MediaScan_ReportsSharedCompletionLogAndResultStatistics()
    {
        File.WriteAllText(Path.Combine(testDirectory, "track.cda"), "audio");

        var drive = new MediaDriveInfo("D:\\", "Disc", testDirectory, DriveType.CDRom, true, 0, 0, 700_000_000);
        var scanner = new MediaCatalogScanner(new FakeDriveProvider([drive]));
        var progressVm = new AddingProgressDialogViewModel();

        var result = scanner.ScanDetailed(new MediaScanOptions("D:\\"), progressVm);

        Assert.Equal(2, result.Documents.Count);
        Assert.Equal(2, result.Statistics.Discovered);
        var logText = progressVm.GetFullLogText();
        Assert.Contains(
            $"Scanning complete. Discovered={result.Statistics.Discovered}, Skipped={result.Statistics.Skipped}, Failed={result.Statistics.Failed}, Documents=2 (5 bytes).",
            logText);
    }

    private sealed class FakeDriveProvider(IReadOnlyList<MediaDriveInfo> drives) : IMediaDriveProvider
    {
        public event EventHandler? DrivesChanged
        {
            add { }
            remove { }
        }

        public IReadOnlyList<MediaDriveInfo> GetSupportedDrives() => drives;

        public MediaDriveInfo? GetDrive(string drivePathOrName) =>
            drives.FirstOrDefault(d => d.Name == drivePathOrName || d.RootDirectory == drivePathOrName);
    }

    [Fact]
    public void FolderScan_WithLegacyProgress_ReportsCorrectly()
    {
        File.WriteAllText(Path.Combine(testDirectory, "legacy.txt"), "legacy content");

        var reports = new List<(string Status, int Percentage)>();
        var progress = new Progress<(string Status, int Percentage)>(p => reports.Add(p));

        var scanner = new FolderCatalogScanner();
        var options = new FolderScanOptions(testDirectory);

        var docs = scanner.Scan(options, progress);

        Assert.NotEmpty(docs);
    }
}
