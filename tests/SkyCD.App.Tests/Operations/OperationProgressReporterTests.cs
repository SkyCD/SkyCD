using System;
using System.Collections.Generic;
using SkyCD.Presentation.Operations;
using Xunit;

namespace SkyCD.App.Tests;

public sealed class OperationProgressReporterTests
{
    private sealed class InlineProgress(Action<OperationProgressReport> handler) : IProgress<OperationProgressReport>
    {
        public void Report(OperationProgressReport value) => handler(value);
    }

    [Fact]
    public void ReportSkipped_FormatsMessageDetailsAndCurrentStage()
    {
        var reports = new List<OperationProgressReport>();
        var reporter = new OperationProgressReporter(new InlineProgress(reports.Add));
        reporter.ReportStage("Scanning files");
        reports.Clear();

        reporter.ReportSkipped("/root/locked.sys", "Access denied");

        var entry = Assert.IsType<OperationLogEntry>(Assert.Single(reports).LogEntry);
        Assert.Equal(OperationLogLevel.ItemSkipped, entry.Level);
        Assert.Equal("Skipped: Access denied", entry.Message);
        Assert.Equal("Access denied", entry.Details);
        Assert.Equal("/root/locked.sys", entry.ItemPath);
        Assert.Equal("Scanning files", entry.Stage);
    }

    [Fact]
    public void ReportFailed_UsesReasonOrExceptionForMessageAndDetails()
    {
        var reports = new List<OperationProgressReport>();
        var reporter = new OperationProgressReporter(new InlineProgress(reports.Add));

        reporter.ReportFailed("/root/bad.bin", "Checksum mismatch");
        var withoutException = Assert.IsType<OperationLogEntry>(Assert.Single(reports).LogEntry);

        Assert.Equal(OperationLogLevel.ItemFailed, withoutException.Level);
        Assert.Equal("Failed: Checksum mismatch", withoutException.Message);
        Assert.Equal("Checksum mismatch", withoutException.Details);

        var exception = new InvalidOperationException("decode failed");
        reports.Clear();
        reporter.ReportFailed("/root/bad.bin", "Checksum mismatch", stage: "Import", exception: exception);

        var withException = Assert.IsType<OperationLogEntry>(Assert.Single(reports).LogEntry);
        Assert.Equal(OperationLogLevel.ItemFailed, withException.Level);
        Assert.Equal("Failed: Checksum mismatch", withException.Message);
        Assert.Equal(exception.ToString(), withException.Details);
        Assert.Equal("Import", withException.Stage);
    }

    [Fact]
    public void LogConvenienceMethods_MapLevelsAndMessageContent()
    {
        var reports = new List<OperationProgressReport>();
        var reporter = new OperationProgressReporter(new InlineProgress(reports.Add));

        reporter.ReportInfo("Info text", "/root/info", "Stage");
        reporter.ReportWarning("Warning text", "/root/warn", "Stage");
        reporter.ReportError("Error text", new InvalidOperationException("boom"), "/root/error", "Stage");

        Assert.Equal(3, reports.Count);
        Assert.Equal(OperationLogLevel.Information, reports[0].LogEntry!.Level);
        Assert.Equal("Info text", reports[0].LogEntry!.Message);
        Assert.Equal(OperationLogLevel.Warning, reports[1].LogEntry!.Level);
        Assert.Equal("Warning text", reports[1].LogEntry!.Message);
        Assert.Equal(OperationLogLevel.Error, reports[2].LogEntry!.Level);
        Assert.Equal("Error text", reports[2].LogEntry!.Message);
        Assert.Contains("boom", reports[2].LogEntry!.Details);
    }
}
