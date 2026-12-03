using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Capabilities.FileFormats;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;
using SkyCD.Plugin.FileFormat.Yaml.Models;

namespace SkyCD.Plugin.FileFormat.Yaml;

public sealed class YamlCatalogPlugin : IFileFormatPluginCapability, IDataLossAwareFileFormatCapability
{
    private const string SchemaVersion = "skycd.catalog.v1";
    private static readonly Encoding StrictUtf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: true,
        throwOnInvalidBytes: true);

    private static readonly IDeserializer Deserializer = new DeserializerBuilder()
        .WithNamingConvention(CamelCaseNamingConvention.Instance)
        .WithDuplicateKeyChecking()
        .Build();

    public FileFormatDescriptor SupportedFormat =>
        new(
            FormatId: "skycd-yaml",
            DisplayName: "SkyCD YAML",
            Extensions: [".yaml", ".yml"],
            MimeTypes: ["application/yaml", "text/yaml"],
            CanRead: true,
            CanWrite: true);

    public bool PreservesCatalogScope => false;

    public FileFormatDataLossAssessment AssessDataLoss(FileFormatDataLossRequest request) =>
        new(FileFormatDataLossAssessmentBuilder.AssessEntries(request,
            FileFormatEntryFieldSupport.Id | FileFormatEntryFieldSupport.ParentId |
            FileFormatEntryFieldSupport.Kind | FileFormatEntryFieldSupport.Size));

    public async Task<FileFormatReadResult> ReadAsync(FileFormatReadRequest request,
        CancellationToken cancellationToken = default)
    {
        try
        {
            using var reader = new StreamReader(request.Source, StrictUtf8, detectEncodingFromByteOrderMarks: true,
                leaveOpen: true);
            var yaml = await reader.ReadToEndAsync(cancellationToken);

            if (ContainsUnsupportedConstruct(yaml))
            {
                return new FileFormatReadResult
                {
                    Success = false,
                    Error = "YAML_UNSUPPORTED_CONSTRUCT: aliases and merge keys are not supported in strict mode."
                };
            }

            var document = Deserializer.Deserialize<YamlCatalogDocument>(yaml);
            if (document is null || !SchemaVersion.Equals(document.SchemaVersion, StringComparison.Ordinal))
            {
                return new FileFormatReadResult
                {
                    Success = false,
                    Error = "YAML_SCHEMA_ERROR: missing or unsupported schemaVersion."
                };
            }

            var rows = (document.Payload ?? [])
                .Select(row => row.ToDictionary(
                    pair => pair.Key,
                    pair => (object?)pair.Value,
                    StringComparer.OrdinalIgnoreCase))
                .ToList();

            return new FileFormatReadResult
            {
                Success = true,
                Payload = rows
            };
        }
        catch (DecoderFallbackException)
        {
            return new FileFormatReadResult
            {
                Success = false,
                Error = "YAML contains invalid UTF-8. Convert the source file to UTF-8 before importing."
            };
        }
        catch (Exception exception)
        {
            return new FileFormatReadResult
            {
                Success = false,
                Error = exception.Message
            };
        }
    }

    private static bool ContainsUnsupportedConstruct(string yaml)
    {
        var parser = new Parser(new StringReader(yaml));
        // A null frame represents a sequence. A mapping starts by expecting a key.
        var expectingKeys = new Stack<bool?>();
        while (parser.MoveNext())
        {
            switch (parser.Current)
            {
                case AnchorAlias:
                    return true;
                case Scalar { Style: ScalarStyle.Plain, Value: "<<" }
                    when expectingKeys.TryPeek(out var expectingKey) && expectingKey == true:
                    return true;
                case Scalar:
                    AdvanceMapping();
                    break;
                case MappingStart:
                    AdvanceMapping();
                    expectingKeys.Push(true);
                    break;
                case SequenceStart:
                    AdvanceMapping();
                    expectingKeys.Push(null);
                    break;
                case MappingEnd or SequenceEnd:
                    expectingKeys.Pop();
                    break;
            }
        }

        return false;

        void AdvanceMapping()
        {
            if (expectingKeys.TryPeek(out var expectingKey) && expectingKey is bool isKey)
            {
                expectingKeys.Pop();
                expectingKeys.Push(!isKey);
            }
        }
    }

    public async Task<FileFormatWriteResult> WriteAsync(FileFormatWriteRequest request,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            var rows = request.Payload is JsonElement { ValueKind: JsonValueKind.Array } jsonRows
                ? jsonRows.Deserialize<List<Dictionary<string, object?>>>()
                : request.Payload as List<Dictionary<string, object?>>;
            if (rows is null)
            {
                throw new InvalidOperationException("YAML payload must be a list of row dictionaries.");
            }

            var serializedRows = rows
                .Select(row => new SortedDictionary<string, string?>(StringComparer.Ordinal)
                {
                    ["kind"] = row.TryGetValue("kind", out var kind) ? kind?.ToString() : null,
                    ["name"] = row.TryGetValue("name", out var name) ? name?.ToString() : null,
                    ["nodeId"] = row.TryGetValue("nodeId", out var nodeId) ? nodeId?.ToString() : null,
                    ["parentId"] = row.TryGetValue("parentId", out var parentId) ? parentId?.ToString() : null,
                    ["sizeBytes"] = row.TryGetValue("sizeBytes", out var sizeBytes) ? sizeBytes?.ToString() : null,
                    ["contentsState"] = row.TryGetValue("contentsState", out var state) ? state?.ToString() : null
                });
            if (!request.PreserveInputOrder)
            {
                serializedRows = serializedRows.OrderBy(row => row["nodeId"], StringComparer.Ordinal);
            }

            var document = new
            {
                schemaVersion = SchemaVersion,
                payload = serializedRows.ToList()
            };

            var serializer = new SerializerBuilder()
                .WithNamingConvention(CamelCaseNamingConvention.Instance)
                .WithEventEmitter(next => new LineBreakQuotingEmitter(next))
                .DisableAliases()
                .WithQuotingNecessaryStrings()
                .ConfigureDefaultValuesHandling(DefaultValuesHandling.OmitNull)
                .Build();

            var yaml = serializer.Serialize(document);
            await using var writer = new StreamWriter(request.Target, new UTF8Encoding(false), leaveOpen: true);
            await writer.WriteAsync(yaml.AsMemory(), cancellationToken);
            await writer.FlushAsync(cancellationToken);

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
}
