using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.FileFormats;
using SkyCD.SDK.Capabilities.FileFormats;
using SkyCD.SDK.Localization;
using SkyCD.Plugin.FileFormat.LegacySkyCD.Models;
using SkyCD.Plugin.FileFormat.LegacySkyCD.Parsing;

namespace SkyCD.Plugin.FileFormat.LegacySkyCD;

public sealed class LegacyAscdPlugin(ITranslationProvider? translations = null) :
    IFileFormatPluginCapability, IDataLossAwareFileFormatCapability, ILocalizationPluginCapability
{
    private static readonly EmbeddedTranslationCatalog Catalogs =
        new(typeof(LegacyAscdPlugin).Assembly, "SkyCD.Plugin.FileFormat.LegacySkyCD.Translations.");

    public IReadOnlyDictionary<string, string> GetTranslations() => Catalogs.GetTranslations();

    public IEnumerable<string> GetSupportedCultures() => Catalogs.GetSupportedCultures();

    public string? GetCatalog(string cultureName) => Catalogs.GetCatalog(cultureName);

    private const string StatusNameKey = "skycd.status_name";
    private const string MetadataPrefix = "# skycd.metadata ";
    private static readonly JsonSerializerOptions MetadataJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private const string FormatHeaderPrefix = "# format: skycd-nf";
    private static readonly StringComparer KeyComparer = StringComparer.OrdinalIgnoreCase;

    public FileFormatDescriptor SupportedFormat =>
        new(
            FormatId: "legacy-ascd",
            DisplayName: "SkyCD Advanced Format",
            Extensions: [".ascd"],
            MimeTypes: ["application/vnd.skycd.ascd"],
            CanRead: true,
            CanWrite: true);

    public int ExactPropertyNamesVersion => 1;

    public bool PreservesCatalogScope => false;

    public FileFormatDataLossAssessment AssessDataLoss(FileFormatDataLossRequest request) =>
        new(FileFormatDataLossAssessmentBuilder.AssessEntries(request,
            FileFormatEntryFieldSupport.Id | FileFormatEntryFieldSupport.ParentId |
            FileFormatEntryFieldSupport.Kind | FileFormatEntryFieldSupport.Size |
            FileFormatEntryFieldSupport.Properties | FileFormatEntryFieldSupport.Status));

    private string Translate(string key, string fallback, params object[] arguments)
    {
        var translated = arguments.Length == 0 ? translations?.Get(key) : translations?.Format(key, arguments);
        return translated is null || translated == key
            ? string.Format(CultureInfo.InvariantCulture, fallback, arguments)
            : translated;
    }

    private string FormatLineError(int lineNumber, string detail) =>
        Translate("message.ascd_reader.line_error", "Line {0}: {1}", lineNumber, detail);

    private string FormatHistoricalReadError(int lineNumber, Exception exception)
    {
        var detail = exception switch
        {
            DuplicateLegacyAscdPropertyException duplicate => Translate("message.ascd_reader.duplicate_property",
                "The historical ASCD properties contain a duplicate key '{0}'.", duplicate.PropertyName),
            UnsupportedHistoricalAscdPropertyException unsupported => Translate("message.ascd_reader.unsupported_property",
                "The historical ASCD property '{0}' cannot be represented without data loss.", unsupported.PropertyName),
            _ => Translate("message.ascd_reader.invalid_historical_properties", "Could not read the historical ASCD record properties.")
        };
        return FormatLineError(lineNumber, detail);
    }

    public async Task<FileFormatReadResult> ReadAsync(FileFormatReadRequest request,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            using var compressed = new DeflateStream(request.Source, CompressionMode.Decompress, leaveOpen: true);
            using var reader = await AscdTextEncoding.CreateReaderAsync(compressed, cancellationToken);

            var lineNumber = 0;
            string? header = null;
            while ((header = await reader.ReadLineAsync(cancellationToken)) is not null)
            {
                lineNumber++;
                if (!string.IsNullOrWhiteSpace(header))
                {
                    break;
                }
            }

            if (header is null || !TryParseHeaderVersion(header, out var version))
            {
                return new FileFormatReadResult
                {
                    Success = false,
                    Error = Translate("message.ascd_reader.invalid_header", "Missing or invalid header. Expected '# format: skycd-nf <version>'.")
                };
            }

            var documents = new List<Dictionary<string, object?>>();
            Dictionary<string, object?>? metadata = null;
            string? line;
            var processed = 0;
            while ((line = await reader.ReadLineAsync(cancellationToken)) is not null)
            {
                cancellationToken.ThrowIfCancellationRequested();
                lineNumber++;
                if (string.IsNullOrWhiteSpace(line))
                {
                    continue;
                }

                var trimmedLine = line.Trim();
                if (trimmedLine.StartsWith(MetadataPrefix, StringComparison.Ordinal))
                {
                    if (metadata is not null || !TryReadMetadata(trimmedLine[MetadataPrefix.Length..], out metadata))
                    {
                        return new FileFormatReadResult
                        {
                            Success = false,
                            Error = FormatLineError(lineNumber, Translate("message.ascd_reader.invalid_metadata", "Invalid catalog metadata."))
                        };
                    }

                    continue;
                }

                Dictionary<string, object?> document;
                bool parsedDocument;
                try
                {
                    parsedDocument = TryParseDocumentRecord(trimmedLine, out document);
                }
                catch (Exception exception) when (exception is DuplicateLegacyAscdPropertyException or
                    UnsupportedHistoricalAscdPropertyException or InvalidOperationException)
                {
                    return new FileFormatReadResult
                    {
                        Success = false,
                        Error = FormatHistoricalReadError(lineNumber, exception)
                    };
                }

                if (parsedDocument)
                {
                    if (document.Remove(StatusNameKey, out var statusName))
                    {
                        document["status"] = statusName;
                    }

                    documents.Add(document);
                    processed++;
                    request.Progress?.Report(Math.Min(99, processed % 100));
                    continue;
                }

                if (trimmedLine.StartsWith('{'))
                {
                    return new FileFormatReadResult
                    {
                        Success = false,
                        Error = FormatLineError(lineNumber, Translate("message.ascd_reader.invalid_json", "Invalid JSON record."))
                    };
                }

                if (!LooksLikeLegacyRecord(trimmedLine))
                {
                    continue;
                }

                if (!TryParseLegacyRecord(trimmedLine, out var entry, out var legacyError))
                {
                    return new FileFormatReadResult
                    {
                        Success = false,
                        Error = FormatLineError(lineNumber, legacyError!)
                    };
                }

                documents.Add(ToDocument(entry));
                processed++;
                request.Progress?.Report(Math.Min(99, processed % 100));
            }

            if (metadata is not null)
            {
                metadata.Add("nodes", documents);
            }

            request.Progress?.Report(100);
            return new FileFormatReadResult
            {
                Success = true,
                Payload = (object?)metadata ?? documents
            };
        }
        catch (DecoderFallbackException)
        {
            return new FileFormatReadResult
            {
                Success = false,
                Error = Translate("message.ascd_reader.invalid_encoding", "ASCD contains invalid text for its Unicode encoding.")
            };
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return new FileFormatReadResult
            {
                Success = false,
                Error = exception.Message
            };
        }
    }

    public async Task<FileFormatWriteResult> WriteAsync(FileFormatWriteRequest request,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            var (rows, metadata) = UnwrapPayload(request.Payload);
            var entries = ResolveEntries(rows, out var versionHint);
            using var compressed = new DeflateStream(request.Target, CompressionMode.Compress, leaveOpen: true);
            using var writer = new StreamWriter(compressed, Encoding.UTF8, leaveOpen: true);

            var version = string.IsNullOrWhiteSpace(versionHint) ? "1.0" : versionHint.Trim();
            await writer.WriteLineAsync($"{FormatHeaderPrefix} {version}".AsMemory(), cancellationToken);

            if (metadata.Count > 0)
            {
                // Older readers treat lines containing VALUES followed by '(' as historical rows.
                var json = JsonSerializer.Serialize(metadata, MetadataJsonOptions)
                    .Replace("(", """\u0028""", StringComparison.Ordinal);
                await writer.WriteLineAsync((MetadataPrefix + json).AsMemory(), cancellationToken);
            }

            for (var index = 0; index < entries.Count; index++)
            {
                var line = BuildDocumentRecordLine(entries[index]);
                await writer.WriteLineAsync(line.AsMemory(), cancellationToken);

                request.Progress?.Report((int)((index + 1d) / Math.Max(1, entries.Count) * 100d));
            }

            await writer.FlushAsync(cancellationToken);
            request.Progress?.Report(100);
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

    private static bool TryReadMetadata(string json, out Dictionary<string, object?> metadata)
    {
        var fields = new Dictionary<string, object?>(StringComparer.Ordinal);
        metadata = fields;
        try
        {
            using var document = JsonDocument.Parse(json);
            return document.RootElement.ValueKind == JsonValueKind.Object &&
                document.RootElement.EnumerateObject().All(property =>
                    property.Name != "nodes" && fields.TryAdd(property.Name, property.Value.Clone()));
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static (object? Rows, Dictionary<string, object?> Metadata) UnwrapPayload(object? payload)
    {
        if (payload is JsonElement { ValueKind: JsonValueKind.Object } json &&
            json.TryGetProperty("nodes", out var nodes))
        {
            return (nodes, json.EnumerateObject().Where(property => property.Name != "nodes")
                .ToDictionary(property => property.Name, property => (object?)property.Value, StringComparer.Ordinal));
        }

        if (payload is IReadOnlyDictionary<string, object?> fields && fields.TryGetValue("nodes", out var rows))
        {
            return (rows, fields.Where(field => field.Key != "nodes")
                .ToDictionary(field => field.Key, field => field.Value, StringComparer.Ordinal));
        }

        return (payload, []);
    }

    private static bool TryParseHeaderVersion(string headerLine, out string version)
    {
        var trimmed = headerLine.Trim();
        if (!trimmed.StartsWith(FormatHeaderPrefix, StringComparison.OrdinalIgnoreCase))
        {
            version = string.Empty;
            return false;
        }

        version = trimmed.Length == FormatHeaderPrefix.Length
            ? "1.0"
            : trimmed[FormatHeaderPrefix.Length..].Trim();
        if (string.IsNullOrWhiteSpace(version))
        {
            version = "1.0";
        }

        return true;
    }

    private bool TryParseLegacyRecord(string line, out LegacyAscdEntry entry, out string error)
    {
        if (!LooksLikeLegacyRecord(line))
        {
            entry = null!;
            error = Translate("message.ascd_reader.unsupported_record", "Unsupported record line format.");
            return false;
        }

        // Trim trailing semicolons and whitespaces for legacy parser tolerance
        line = line.TrimEnd(' ', '\t', '\r', '\n', ';');
        var valuesTokenIndex = line.IndexOf("VALUES", StringComparison.OrdinalIgnoreCase);
        if (valuesTokenIndex < 0)
        {
            entry = null!;
            error = Translate("message.ascd_reader.missing_values", "Missing VALUES clause.");
            return false;
        }

        var openParen = line.IndexOf('(', valuesTokenIndex);
        // the drop table might have parenthesis? Usually not. Let's find the closing parenthesis of the VALUES clause.

        var closeParen = -1;
        var inQuotes = false;
        for (var i = openParen + 1; i < line.Length; i++)
        {
            if (line[i] == '\'')
            {
                // Doubled quotes toggle twice. Backslashes are literal.
                inQuotes = !inQuotes;
            }

            if (!inQuotes && line[i] == ')')
            {
                closeParen = i;
                break;
            }
        }

        if (closeParen <= openParen)
        {
            entry = null!;
            error = Translate("message.ascd_reader.multiple_values_statements", "Only a single VALUES(...) statement is supported.");
            return false;
        }

        if (!TryParseQuotedFields(line, openParen + 1, closeParen - 1, out var values, out error))
        {
            entry = null!;
            return false;
        }

        if (values.Count != 7)
        {
            entry = null!;
            error = Translate("message.ascd_reader.wrong_value_count", "Expected 7 values but found {0}.", values.Count);
            return false;
        }

        var appId = values[6];
        if (appId == "<?Application_ID?>")
        {
            appId = Guid.Empty.ToString();
        }

        entry = new LegacyAscdEntry
        {
            Id = values[0],
            Name = values[1],
            ParentId = values[2],
            Type = values[3],
            PropertiesXml = values[4],
            SizeBytes = TryParseSize(values[5]),
            ApplicationId = appId
        };
        error = string.Empty;
        return true;
    }

    private bool TryParseQuotedFields(string text, int startIndex, int endIndex, out List<string> values,
        out string error)
    {
        values = [];
        var index = startIndex;

        while (index <= endIndex)
        {
            while (index <= endIndex && char.IsWhiteSpace(text[index]))
            {
                index++;
            }

            if (index > endIndex || text[index] != '\'')
            {
                error = Translate("message.ascd_reader.expected_quoted_value", "Expected quoted value.");
                return false;
            }

            index++;
            var builder = new StringBuilder();
            var closed = false;
            while (index <= endIndex)
            {
                var ch = text[index];
                if (ch == '\'')
                {
                    if (index + 1 <= endIndex && text[index + 1] == '\'')
                    {
                        builder.Append('\'');
                        index += 2;
                        continue;
                    }

                    closed = true;
                    index++;
                    break;
                }

                builder.Append(ch);
                index++;
            }

            if (!closed)
            {
                error = Translate("message.ascd_reader.unterminated_quoted_value", "Unterminated quoted value.");
                return false;
            }

            values.Add(builder.ToString());

            while (index <= endIndex && char.IsWhiteSpace(text[index]))
            {
                index++;
            }

            if (index <= endIndex)
            {
                if (text[index] != ',')
                {
                    error = Translate("message.ascd_reader.expected_comma", "Expected comma delimiter between values.");
                    return false;
                }

                index++;
            }
        }

        error = string.Empty;
        return true;
    }

    private static long TryParseSize(string raw) =>
        long.TryParse(raw, out var parsed) ? parsed : 0L;

    private static Dictionary<string, object?> ToDocument(LegacyAscdEntry entry)
    {
        var normalizedType = NormalizeLegacyType(entry.Type);
        var parentId = entry.ParentId is "-1" or "" ? null : entry.ParentId;

        var row = new Dictionary<string, object?>(KeyComparer)
        {
            ["id"] = entry.Id,
            ["name"] = entry.Name,
            ["parentId"] = parentId,
            ["type"] = normalizedType,
            ["size"] = entry.SizeBytes,
            ["childrenCount"] = entry.ChildrenCount,
            ["properties"] = entry.PropertiesXml,
            ["contentsState"] = entry.ContentsState,
            // Compatibility
            ["legacyType"] = entry.Type,
            ["applicationId"] = string.IsNullOrWhiteSpace(entry.ApplicationId) ? Guid.Empty.ToString() : entry.ApplicationId
        };
        if (entry.FullPath is not null)
        {
            row["fullPath"] = entry.FullPath;
        }

        if (entry.Kind is not null)
        {
            row["kind"] = entry.Kind;
        }

        if (entry.Status is not null)
        {
            row["status"] = entry.Status;
        }

        if (entry.Icon is not null)
        {
            row["icon"] = entry.Icon;
        }

        return row;
    }

    private static bool TryParseDocumentRecord(string line, out Dictionary<string, object?> document)
    {
        if (string.IsNullOrWhiteSpace(line))
        {
            document = null!;
            return false;
        }

        try
        {
            using var parsed = JsonDocument.Parse(line);
            if (parsed.RootElement.ValueKind != JsonValueKind.Object)
            {
                document = default!;
                return false;
            }

            document = new Dictionary<string, object?>(KeyComparer);
            var sawProperties = false;
            var sawHistoricalObject = false;
            foreach (var property in parsed.RootElement.EnumerateObject())
            {
                if (KeyComparer.Equals(property.Name, "properties"))
                {
                    var isHistoricalObject = property.Value.ValueKind == JsonValueKind.Object;
                    if (sawProperties && (sawHistoricalObject || isHistoricalObject))
                    {
                        throw new DuplicateLegacyAscdPropertyException("properties");
                    }

                    sawProperties = true;
                    sawHistoricalObject = isHistoricalObject;
                    if (isHistoricalObject)
                    {
                        document[property.Name] = LegacyAscdPropertyValueCodec.WriteHistoricalProperties(property.Value);
                        continue;
                    }
                }

                document[property.Name] = property.Value.ValueKind switch
                {
                    JsonValueKind.Null => null,
                    JsonValueKind.Number when property.Value.TryGetInt64(out var number) => number,
                    _ => property.Value.ToString()
                };
            }

            return true;
        }
        catch (JsonException)
        {
            document = null!;
            return false;
        }
    }

    private static string BuildDocumentRecordLine(LegacyAscdEntry entry)
    {
        var document = ToDocument(entry);
        if (document.Remove("status", out var statusName) && statusName is string name && !string.IsNullOrWhiteSpace(name))
        {
            document[StatusNameKey] = name;
        }

        return JsonSerializer.Serialize(document);
    }

    private static bool LooksLikeLegacyRecord(string line)
    {
        var valuesTokenIndex = line.IndexOf("VALUES", StringComparison.OrdinalIgnoreCase);
        if (valuesTokenIndex < 0)
        {
            return false;
        }

        var openParen = line.IndexOf('(', valuesTokenIndex);
        return openParen >= 0;
    }

    private static List<LegacyAscdEntry> ResolveEntries(object? payload, out string? headerVersion)
    {
        headerVersion = "1.0";

        if (payload is LegacyAscdCatalog catalog)
        {
            headerVersion = catalog.HeaderVersion;
            return catalog.Entries;
        }

        if (payload is IEnumerable<Dictionary<string, object?>> rows)
        {
            return rows.Select(FromDocument).ToList();
        }

        if (payload is JsonElement { ValueKind: JsonValueKind.Array } arrayElement)
        {
            return arrayElement.EnumerateArray()
                .Where(static element => element.ValueKind == JsonValueKind.Object)
                .Select(FromJsonDocument)
                .ToList();
        }

        throw new InvalidOperationException("Payload must be document rows or LegacyAscdCatalog.");
    }

    private static LegacyAscdEntry FromDocument(Dictionary<string, object?> row)
    {
        var normalizedType = GetString(row, "type", defaultValue: GetString(row, "kind", defaultValue: "File"));

        var name = row.GetValueOrDefault("name")?.ToString() ?? string.Empty;
        var fullPath = row.GetValueOrDefault("fullPath")?.ToString();
        var defaultId = string.IsNullOrEmpty(name) && !string.IsNullOrWhiteSpace(fullPath)
            ? string.Empty : Guid.NewGuid().ToString();
        var propertiesXml = SerializeProperties(row.GetValueOrDefault("properties"), GetString(row, "propertiesXml"));
        var preserveWrapper = !string.IsNullOrWhiteSpace(fullPath) ||
            LegacyAscdPropertyValueCodec.IsHistoricalPropertiesMarkup(propertiesXml);
        return new LegacyAscdEntry
        {
            Id = GetString(row, "id", defaultValue: GetString(row, "nodeId", defaultValue: defaultId)),
            Name = name,
            FullPath = fullPath,
            Kind = preserveWrapper ? row.GetValueOrDefault("kind")?.ToString() : null,
            Status = GetString(row, "status", GetString(row, "statusName")),
            Icon = preserveWrapper ? row.GetValueOrDefault("icon")?.ToString() : null,
            ParentId = GetString(row, "parentId", defaultValue: "-1"),
            Type = GetString(row, "legacyType", defaultValue: DenormalizeLegacyType(normalizedType)),
            PropertiesXml = propertiesXml,
            SizeBytes = GetLong(row, "size", "sizeBytes"),
            ChildrenCount = GetLong(row, "childrenCount"),
            ContentsState = GetString(row, "contentsState"),
            ApplicationId = GetString(row, "applicationId", defaultValue: Guid.Empty.ToString())
        };
    }

    private static string SerializeProperties(object? raw, string fallback)
    {
        switch (raw)
        {
            case string text:
                return text;
            case JsonElement { ValueKind: JsonValueKind.String } jsonText:
                return jsonText.GetString() ?? fallback;
            case JsonElement { ValueKind: JsonValueKind.Object } element:
                return LegacyAscdPropertyValueCodec.WriteHistoricalProperties(element, validateDesktopNames: true);
            case IDictionary dictionary:
                return LegacyAscdPropertyValueCodec.WriteProperties(dictionary);
        }

        return fallback;
    }

    private static LegacyAscdEntry FromJsonDocument(JsonElement element)
    {
        var normalizedType = ReadJsonString(element, "type") ?? ReadJsonString(element, "kind") ?? "File";

        var name = ReadJsonString(element, "name") ?? string.Empty;
        var fullPath = ReadJsonString(element, "fullPath");
        var defaultId = string.IsNullOrEmpty(name) && !string.IsNullOrWhiteSpace(fullPath)
            ? string.Empty : Guid.NewGuid().ToString();
        var propertiesXml = SerializeProperties(
            ReadJsonProperties(element),
            ReadJsonString(element, "propertiesXml") ?? string.Empty);
        var preserveWrapper = !string.IsNullOrWhiteSpace(fullPath) ||
            LegacyAscdPropertyValueCodec.IsHistoricalPropertiesMarkup(propertiesXml);
        return new LegacyAscdEntry
        {
            Id = ReadJsonString(element, "id") ?? defaultId,
            Name = name,
            FullPath = fullPath,
            Kind = preserveWrapper ? ReadJsonString(element, "kind") : null,
            Status = ReadJsonString(element, "status") ?? ReadJsonString(element, "statusName"),
            Icon = preserveWrapper ? ReadJsonString(element, "icon") : null,
            ParentId = ReadJsonString(element, "parentId") ?? "-1",
            Type = ReadJsonString(element, "legacyType") ?? DenormalizeLegacyType(normalizedType),
            PropertiesXml = propertiesXml,
            SizeBytes = ReadJsonLong(element, "size") ?? ReadJsonLong(element, "sizeBytes") ?? 0L,
            ChildrenCount = ReadJsonLong(element, "childrenCount") ?? 0L,
            ContentsState = ReadJsonString(element, "contentsState"),
            ApplicationId = ReadJsonString(element, "applicationId") ?? Guid.Empty.ToString()
        };
    }

    private static JsonElement? ReadJsonProperties(JsonElement element)
    {
        JsonElement? properties = null;
        foreach (var member in element.EnumerateObject())
        {
            if (!KeyComparer.Equals(member.Name, "properties"))
            {
                continue;
            }

            if (properties is not null)
            {
                throw new DuplicateLegacyAscdPropertyException("properties");
            }

            properties = member.Value;
        }

        return properties;
    }

    private static string GetString(Dictionary<string, object?> row, string key, string defaultValue = "")
    {
        if (row.TryGetValue(key, out var value) && value is not null)
        {
            var raw = value.ToString();
            if (!string.IsNullOrWhiteSpace(raw))
            {
                return raw;
            }
        }

        return defaultValue;
    }

    private static long GetLong(Dictionary<string, object?> row, params string[] keys)
    {
        foreach (var key in keys)
        {
            if (!row.TryGetValue(key, out var value) || value is null)
            {
                continue;
            }

            if (value is long directLong)
            {
                return directLong;
            }

            if (long.TryParse(value.ToString(), out var parsed))
            {
                return parsed;
            }
        }

        return 0L;
    }

    private static string? ReadJsonString(JsonElement element, string propertyName)
    {
        return element.TryGetProperty(propertyName, out var property) ? property.ToString() : null;
    }

    private static long? ReadJsonLong(JsonElement element, string propertyName)
    {
        if (!element.TryGetProperty(propertyName, out var property))
        {
            return null;
        }

        return property.ValueKind switch
        {
            JsonValueKind.Number when property.TryGetInt64(out var number) => number,
            _ when long.TryParse(property.ToString(), out var parsed) => parsed,
            _ => null
        };
    }

    private static string NormalizeLegacyType(string legacyType)
    {
        return legacyType.Trim().ToLowerInvariant() switch
        {
            "scdfolder" => "Folder",
            "scdmedia" or "scdcddisk" => "Media",
            // This spelling is the original enum name, used by historical FTP catalogs.
            "scdnetworkrecource" or "scdnetworkfolder" => "NetworkFolder",
            "scdnetworkresource" => "NetworkResource",
            _ => "File"
        };
    }

    private static string DenormalizeLegacyType(string normalizedType)
    {
        return normalizedType.Trim().ToLowerInvariant() switch
        {
            "folder" => "scdFolder",
            "media" => "scdMedia",
            "networkresource" => "scdNetworkResource",
            "networkfolder" => "scdNetworkRecource",
            _ => "scdFile"
        };
    }
}
