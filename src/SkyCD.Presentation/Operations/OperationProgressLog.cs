using System;

namespace SkyCD.Presentation.Operations;

internal static class OperationProgressLog
{
    public static OperationLogEntry CreateEntry(
        OperationLogLevel level,
        string message,
        string? stage = null,
        string? itemPath = null,
        string? details = null) =>
        new(level, message, stage, itemPath, details);

    public static void ReportInfo(
        IOperationProgress progress,
        string message,
        string? itemPath = null,
        string? stage = null) =>
        progress.ReportLog(OperationLogLevel.Information, message, stage, itemPath);

    public static void ReportWarning(
        IOperationProgress progress,
        string message,
        string? itemPath = null,
        string? stage = null) =>
        progress.ReportLog(OperationLogLevel.Warning, message, stage, itemPath);

    public static void ReportError(
        IOperationProgress progress,
        string message,
        Exception? exception = null,
        string? itemPath = null,
        string? stage = null) =>
        progress.ReportLog(OperationLogLevel.Error, message, stage, itemPath, exception?.ToString());

    public static void ReportSkipped(
        IOperationProgress progress,
        string itemPath,
        string reason,
        string? stage = null) =>
        progress.ReportLog(OperationLogLevel.ItemSkipped, FormatSkippedMessage(reason), stage, itemPath, reason);

    public static void ReportFailed(
        IOperationProgress progress,
        string itemPath,
        string reason,
        string? stage = null,
        Exception? exception = null) =>
        progress.ReportLog(
            OperationLogLevel.ItemFailed,
            FormatFailedMessage(reason),
            stage,
            itemPath,
            exception?.ToString() ?? reason);

    public static string FormatSkippedMessage(string reason) => $"Skipped: {reason}";

    public static string FormatFailedMessage(string reason) => $"Failed: {reason}";
}
