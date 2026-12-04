using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;
using SkyCD.SDK.Capabilities.FileFormats;

namespace SkyCD.Plugin.FileFormat.XmlCatalog.Export;

public sealed class XmlCatalogPlugin : IFileFormatPluginCapability, IDataLossAwareFileFormatCapability
{
    private const string NamespaceUri = "urn:skycd:catalog";
    private const string SchemaVersion = "1.0";

    public FileFormatDescriptor SupportedFormat =>
        new(
            FormatId: "skycd-xml",
            DisplayName: "SkyCD XML catalog export",
            Extensions: [".xml"],
            MimeTypes: ["application/xml", "text/xml"],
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
        try
        {
            var settings = new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null
            };

            using var reader = XmlReader.Create(request.Source, settings);
            var document = new XmlDocument
            {
                XmlResolver = null
            };
            document.Load(reader);

            var root = document.DocumentElement;
            if (root is null || root.LocalName != "catalog" || root.NamespaceURI != NamespaceUri)
            {
                return Task.FromResult(new FileFormatReadResult
                {
                    Success = false,
                    Error = "Invalid XML root element. Expected skycd:catalog."
                });
            }

            var version = root.GetAttribute("schemaVersion");
            if (!version.Equals(SchemaVersion, StringComparison.Ordinal))
            {
                return Task.FromResult(new FileFormatReadResult
                {
                    Success = false,
                    Error = $"Unsupported schema version '{version}'."
                });
            }

            var rows = new List<Dictionary<string, object?>>();
            foreach (XmlElement nodeElement in root.GetElementsByTagName("node", NamespaceUri))
            {
                rows.Add(new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
                {
                    ["NodeId"] = nodeElement.GetAttribute("nodeId"),
                    ["ParentId"] = nodeElement.GetAttribute("parentId"),
                    ["Kind"] = nodeElement.GetAttribute("kind"),
                    ["Name"] = nodeElement.GetAttribute("name"),
                    ["SizeBytes"] = nodeElement.GetAttribute("sizeBytes"),
                    ["ContentsState"] = nodeElement.GetAttribute("contentsState")
                });
            }

            return Task.FromResult(new FileFormatReadResult
            {
                Success = true,
                Payload = rows
            });
        }
        catch (Exception exception)
        {
            return Task.FromResult(new FileFormatReadResult
            {
                Success = false,
                Error = exception.Message
            });
        }
    }

    public async Task<FileFormatWriteResult> WriteAsync(FileFormatWriteRequest request,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            IEnumerable<Dictionary<string, object?>> rows = ResolveRows(request.Payload);
            if (!request.PreserveInputOrder)
            {
                rows = rows.OrderBy(row => ParseSortKey(row, "NodeId"))
                    .ThenBy(row => GetValue(row, "Name"), StringComparer.Ordinal);
            }

            var settings = new XmlWriterSettings
            {
                Encoding = new UTF8Encoding(false),
                Indent = true,
                Async = true
            };

            await using var writer = XmlWriter.Create(request.Target, settings);
            await writer.WriteStartDocumentAsync();
            await writer.WriteStartElementAsync("skycd", "catalog", NamespaceUri);
            await writer.WriteAttributeStringAsync(null, "schemaVersion", null, SchemaVersion);

            foreach (var row in rows)
            {
                cancellationToken.ThrowIfCancellationRequested();
                await writer.WriteStartElementAsync("skycd", "node", NamespaceUri);
                await writer.WriteAttributeStringAsync(null, "nodeId", null, GetValue(row, "NodeId"));
                await writer.WriteAttributeStringAsync(null, "parentId", null, GetValue(row, "ParentId"));
                await writer.WriteAttributeStringAsync(null, "kind", null, GetValue(row, "Kind"));
                await writer.WriteAttributeStringAsync(null, "name", null, GetValue(row, "Name"));
                await writer.WriteAttributeStringAsync(null, "sizeBytes", null, GetValue(row, "SizeBytes"));
                var contentsState = GetValue(row, "contentsState");
                if (!string.IsNullOrWhiteSpace(contentsState))
                {
                    await writer.WriteAttributeStringAsync(null, "contentsState", null, contentsState);
                }

                await writer.WriteEndElementAsync();
            }

            await writer.WriteEndElementAsync();
            await writer.WriteEndDocumentAsync();
            await writer.FlushAsync();
            cancellationToken.ThrowIfCancellationRequested();
            return new FileFormatWriteResult { Success = true };
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return new FileFormatWriteResult
            {
                Success = false,
                Error = exception.Message
            };
        }
    }

    private static List<Dictionary<string, object?>> ResolveRows(object? payload)
    {
        var rows = payload is JsonElement { ValueKind: JsonValueKind.Array } jsonRows
            ? jsonRows.Deserialize<List<Dictionary<string, object?>>>()
            : payload as List<Dictionary<string, object?>>;
        return rows ?? throw new InvalidOperationException("XML payload must be a row list or JSON array.");
    }

    private static string GetValue(IReadOnlyDictionary<string, object?> row, string key)
    {
        if (!row.TryGetValue(key, out var value))
        {
            value = row.FirstOrDefault(field => field.Key.Equals(key, StringComparison.OrdinalIgnoreCase)).Value;
        }

        return Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty;
    }

    private static long ParseSortKey(IReadOnlyDictionary<string, object?> row, string key)
    {
        var value = GetValue(row, key);
        return long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : long.MaxValue;
    }
}
