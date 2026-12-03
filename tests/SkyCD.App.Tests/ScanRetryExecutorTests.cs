using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using SkyCD.Presentation.Operations;
using SkyCD.Presentation.Scanning;
using Xunit;

namespace SkyCD.App.Tests;

public sealed class ScanRetryExecutorTests
{
    [Fact]
    public void TransientFailure_RetriesUntilSuccess()
    {
        var progress = new RecordingProgress();
        using var context = CreateContext(progress, maxRetries: 3);
        var calls = 0;

        var result = ScanRetryExecutor.Execute(context, "item", "enumerate-files", () =>
        {
            calls++;
            if (calls < 3)
            {
                throw new IOException("Device not ready");
            }

            return 42;
        });

        Assert.Equal(42, result);
        Assert.Equal(3, calls);
        Assert.Equal(2, progress.Warnings.Count);
    }

    [Fact]
    public void PermanentFailure_IsNotRetried()
    {
        var progress = new RecordingProgress();
        using var context = CreateContext(progress, maxRetries: 3);
        var calls = 0;

        var exception = Assert.Throws<UnauthorizedAccessException>(() =>
            ScanRetryExecutor.Execute<int>(context, "item", "enumerate-files", () =>
            {
                calls++;
                throw new UnauthorizedAccessException("Access denied");
            }));

        Assert.Equal("Access denied", exception.Message);
        Assert.Equal(1, calls);
        Assert.Empty(progress.Warnings);
    }

    [Fact]
    public void Exhaustion_ThrowsTypedExceptionWithDetails()
    {
        var progress = new RecordingProgress();
        using var context = CreateContext(progress, maxRetries: 2);
        var calls = 0;
        var inner = new IOException("Media disconnected");

        var exhausted = Assert.Throws<ScanRetryExhaustedException>(() =>
            ScanRetryExecutor.Execute<int>(context, "/media/item", "enumerate-files", () =>
            {
                calls++;
                throw inner;
            }));

        Assert.Equal(3, calls);
        Assert.Equal("/media/item", exhausted.Path);
        Assert.Equal("enumerate-files", exhausted.Stage);
        Assert.Equal(3, exhausted.Attempts);
        Assert.Same(inner, exhausted.InnerException);
        Assert.Equal(2, progress.Warnings.Count);
        Assert.Contains("attempt 1/3", progress.Warnings[0]);
        Assert.Contains("attempt 2/3", progress.Warnings[1]);
    }

    [Fact]
    public void Cancellation_DuringRetryDelay_ThrowsPromptly()
    {
        using var cts = new CancellationTokenSource();
        var progress = new RecordingProgress(_ => cts.CancelAfter(TimeSpan.FromMilliseconds(50)));
        using var context = new ScanOperationContext(
            new ScanTraversalOptions
            {
                MaxRetries = 100,
                RetryDelay = TimeSpan.FromSeconds(30)
            },
            progress,
            cts.Token);
        var calls = 0;
        var stopwatch = Stopwatch.StartNew();

        Assert.ThrowsAny<OperationCanceledException>(() =>
            ScanRetryExecutor.Execute<int>(context, "item", "enumerate-files", () =>
            {
                calls++;
                throw new IOException("Temporary disconnect");
            }));

        stopwatch.Stop();
        Assert.Equal(1, calls);
        Assert.True(
            stopwatch.Elapsed < TimeSpan.FromSeconds(10),
            $"Cancellation during the retry delay took {stopwatch.Elapsed}.");
    }

    private static ScanOperationContext CreateContext(RecordingProgress progress, int maxRetries) =>
        new(
            new ScanTraversalOptions
            {
                MaxRetries = maxRetries,
                RetryDelay = TimeSpan.Zero
            },
            progress);

    private sealed class RecordingProgress(Action<string>? onWarning = null) : IOperationProgress
    {
        public List<string> Warnings { get; } = [];

        public void Report(OperationProgressReport value)
        {
        }

        public void ReportStage(
            string stageName,
            double? stagePercentage = null,
            double? overallPercentage = null,
            long? stageCurrent = null,
            long? stageTotal = null,
            long? overallCurrent = null,
            long? overallTotal = null)
        {
        }

        public void ReportItem(
            string currentItem,
            double? stagePercentage = null,
            double? overallPercentage = null,
            long? stageCurrent = null,
            long? stageTotal = null,
            long? overallCurrent = null,
            long? overallTotal = null)
        {
        }

        public void ReportOverall(
            double? overallPercentage,
            long? overallCurrent = null,
            long? overallTotal = null,
            string? operationTitle = null)
        {
        }

        public void ReportLog(
            OperationLogLevel level,
            string message,
            string? stage = null,
            string? itemPath = null,
            string? details = null)
        {
        }

        public void ReportInfo(string message, string? itemPath = null, string? stage = null)
        {
        }

        public void ReportWarning(string message, string? itemPath = null, string? stage = null)
        {
            Warnings.Add(message);
            onWarning?.Invoke(message);
        }

        public void ReportError(string message, Exception? exception = null, string? itemPath = null, string? stage = null)
        {
        }

        public void ReportSkipped(string itemPath, string reason, string? stage = null)
        {
        }

        public void ReportFailed(string itemPath, string reason, string? stage = null, Exception? exception = null)
        {
        }
    }
}
