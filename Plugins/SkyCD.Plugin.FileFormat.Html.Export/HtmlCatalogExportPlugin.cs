using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Capabilities.FileFormats;

namespace SkyCD.Plugin.FileFormat.Html.Export;

public sealed class HtmlCatalogExportPlugin : IFileFormatPluginCapability, IDataLossAwareFileFormatCapability
{
    public FileFormatDescriptor SupportedFormat =>
        new(
            FormatId: "skycd-html",
            DisplayName: "SkyCD HTML Export",
            Extensions: [".html"],
            MimeTypes: ["text/html"],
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
            Error = "HTML export plugin is write-only."
        });
    }

    public async Task<FileFormatWriteResult> WriteAsync(FileFormatWriteRequest request,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var rows = request.Payload as List<Dictionary<string, object?>>
                       ?? throw new InvalidOperationException(
                           "HTML export payload must be a list of row dictionaries.");

            var orderedRows = rows
                .OrderBy(row => row.TryGetValue("nodeId", out var nodeId) ? nodeId?.ToString() : null,
                    StringComparer.Ordinal)
                .ToList();

            var builder = new StringBuilder();
            builder.AppendLine("<!doctype html>");
            builder.AppendLine("<html lang=\"en\">");
            builder.AppendLine("<head><meta charset=\"utf-8\"><title>SkyCD Catalog Export</title>");
            builder.AppendLine("<style>.catalog-name { white-space: pre-wrap; overflow-wrap: anywhere; }</style></head>");
            builder.AppendLine("<body>");
            builder.AppendLine("<h1>SkyCD Catalog Export</h1>");
            builder.AppendLine("<nav><ul>");

            for (var index = 0; index < orderedRows.Count; index++)
            {
                var name = WebUtility.HtmlEncode(GetValue(orderedRows[index], "name"));
                builder.AppendLine($"<li><a class=\"catalog-name\" href=\"#{GetSectionId(index)}\">{name}</a></li>");
            }

            builder.AppendLine("</ul></nav>");
            builder.AppendLine("<main>");

            for (var index = 0; index < orderedRows.Count; index++)
            {
                var row = orderedRows[index];
                var nodeId = WebUtility.HtmlEncode(GetValue(row, "nodeId"));
                var parentId = WebUtility.HtmlEncode(GetValue(row, "parentId"));
                var kind = WebUtility.HtmlEncode(GetValue(row, "kind"));
                var name = WebUtility.HtmlEncode(GetValue(row, "name"));
                var sizeBytes = WebUtility.HtmlEncode(GetValue(row, "sizeBytes"));

                builder.AppendLine($"<section id=\"{GetSectionId(index)}\">");
                builder.AppendLine($"<h2 class=\"catalog-name\">{name}</h2>");
                builder.AppendLine("<ul>");
                builder.AppendLine($"<li>ID: {nodeId}</li>");
                builder.AppendLine($"<li>Kind: {kind}</li>");
                builder.AppendLine($"<li>ParentId: {parentId}</li>");
                builder.AppendLine($"<li>SizeBytes: {sizeBytes}</li>");
                builder.AppendLine("</ul>");
                builder.AppendLine("</section>");
            }

            builder.AppendLine("</main>");
            builder.AppendLine("</body>");
            builder.AppendLine("</html>");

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

    private static string GetSectionId(int index) =>
        FormattableString.Invariant($"node-{index + 1}");

    private static string GetValue(IReadOnlyDictionary<string, object?> row, string key)
    {
        return row.TryGetValue(key, out var value) ? value?.ToString() ?? string.Empty : string.Empty;
    }
}
