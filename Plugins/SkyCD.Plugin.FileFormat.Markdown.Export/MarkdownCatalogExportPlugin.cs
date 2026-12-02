using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Capabilities.FileFormats;

namespace SkyCD.Plugin.FileFormat.Markdown.Export;

public sealed class MarkdownCatalogExportPlugin : IFileFormatPluginCapability, IDataLossAwareFileFormatCapability
{
    public FileFormatDescriptor SupportedFormat =>
        new(
            FormatId: "skycd-md",
            DisplayName: "SkyCD Markdown Export",
            Extensions: [".md"],
            MimeTypes: ["text/markdown"],
            CanRead: false,
            CanWrite: true);

    public bool PreservesCatalogScope => false;

    public FileFormatDataLossAssessment AssessDataLoss(FileFormatDataLossRequest request) =>
        new(FileFormatDataLossAssessmentBuilder.AssessEntries(request,
            FileFormatEntryFieldSupport.Id | FileFormatEntryFieldSupport.ParentId |
            FileFormatEntryFieldSupport.Kind | FileFormatEntryFieldSupport.Size));

    public Task<FileFormatReadResult> ReadAsync(FileFormatReadRequest request,
        CancellationToken cancellationToken = default)
    {
        return Task.FromResult(new FileFormatReadResult
        {
            Success = false,
            Error = "Markdown export plugin is write-only."
        });
    }

    public async Task<FileFormatWriteResult> WriteAsync(FileFormatWriteRequest request,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var rows = request.Payload as List<Dictionary<string, object?>>
                       ?? throw new InvalidOperationException(
                           "Markdown export payload must be a list of row dictionaries.");

            if (rows.Any(row => string.IsNullOrWhiteSpace(GetValue(row, "nodeId"))))
            {
                return new FileFormatWriteResult
                {
                    Success = false,
                    Error = "Markdown export requires a nonblank node ID for every row."
                };
            }

            var orderedRows = rows
                .OrderBy(row => row.TryGetValue("nodeId", out var nodeId) ? nodeId?.ToString() : null,
                    StringComparer.Ordinal)
                .ToList();

            var byParent = orderedRows
                .GroupBy(row => GetValue(row, "parentId"))
                .ToDictionary(group => group.Key, group => group.ToList(), StringComparer.Ordinal);

            var builder = new StringBuilder();
            builder.AppendLine("# SkyCD Catalog Export");
            builder.AppendLine();
            builder.AppendLine("## Nodes");

            WriteChildren(builder, byParent, parentId: string.Empty, depth: 0);

            await using var writer = new StreamWriter(request.Target, new UTF8Encoding(false), leaveOpen: true);
            await writer.WriteAsync(builder.ToString().AsMemory(), cancellationToken);
            await writer.FlushAsync(cancellationToken);
            return new FileFormatWriteResult { Success = true };
        }
        catch (Exception exception)
        {
            return new FileFormatWriteResult
            {
                Success = false,
                Error = exception.Message
            };
        }
    }

    private static void WriteChildren(
        StringBuilder builder,
        IReadOnlyDictionary<string, List<Dictionary<string, object?>>> byParent,
        string parentId,
        int depth)
    {
        if (!byParent.TryGetValue(parentId, out var children))
        {
            return;
        }

        foreach (var row in children)
        {
            var indent = new string(' ', depth * 2);
            var kind = FormatCodeSpan(GetValue(row, "kind"));
            var name = EscapeMarkdown(GetValue(row, "name"))
                .Replace("~", "\\~", StringComparison.Ordinal)
                .ReplaceLineEndings("␊");
            var nodeId = FormatCodeSpan($"nodeId={GetValue(row, "nodeId")}");
            var sizeBytes = FormatCodeSpan($"sizeBytes={GetValue(row, "sizeBytes")}");

            builder.AppendLine($"{indent}- {kind} {name} ({nodeId}) ({sizeBytes})");
            WriteChildren(builder, byParent, GetValue(row, "nodeId"), depth + 1);
        }
    }

    private static string GetValue(IReadOnlyDictionary<string, object?> row, string key)
    {
        return row.TryGetValue(key, out var value) ? value?.ToString() ?? string.Empty : string.Empty;
    }

    private static string FormatCodeSpan(string value)
    {
        var longestRun = 0;
        foreach (var run in Regex.EnumerateMatches(value, "`+"))
        {
            longestRun = Math.Max(longestRun, run.Length);
        }

        var delimiter = new string('`', longestRun + 1);
        if (value.StartsWith('`') || value.EndsWith('`') ||
            (value.StartsWith(' ') && value.EndsWith(' ') && value.Trim(' ').Length > 0))
        {
            value = $" {value} ";
        }

        return $"{delimiter}{value}{delimiter}";
    }

    private static string EscapeMarkdown(string value)
    {
        return value
            .Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("&", "\\&", StringComparison.Ordinal)
            .Replace("_", "\\_", StringComparison.Ordinal)
            .Replace("*", "\\*", StringComparison.Ordinal)
            .Replace("[", "\\[", StringComparison.Ordinal)
            .Replace("]", "\\]", StringComparison.Ordinal)
            .Replace("<", "\\<", StringComparison.Ordinal)
            .Replace(">", "\\>", StringComparison.Ordinal)
            .Replace("(", "\\(", StringComparison.Ordinal)
            .Replace(")", "\\)", StringComparison.Ordinal)
            .Replace("`", "\\`", StringComparison.Ordinal);
    }
}
