using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Capabilities.FileFormats;

namespace SkyCD.Plugin.FileFormat.Json.Export;

public sealed class JsonCatalogPlugin : IFileFormatPluginCapability, IDataLossAwareFileFormatCapability
{
    private const string SchemaVersion = "skycd.catalog.v1";
    private static readonly Encoding StrictUtf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: true,
        throwOnInvalidBytes: true);

    public FileFormatDescriptor SupportedFormat =>
        new(
            FormatId: "skycd-json",
            DisplayName: "SkyCD JSON catalog export",
            Extensions: [".json"],
            MimeTypes: ["application/json"],
            CanRead: false,
            CanWrite: true);

    public int ExactPropertyNamesVersion => 1;

    public bool PreservesCatalogScope => false;

    public FileFormatDataLossAssessment AssessDataLoss(FileFormatDataLossRequest request) =>
        new(FileFormatDataLossAssessmentBuilder.AssessEntries(request, FileFormatEntryFieldSupport.All));

    public async Task<FileFormatReadResult> ReadAsync(FileFormatReadRequest request,
        CancellationToken cancellationToken = default)
    {
        try
        {
            using var reader = new StreamReader(request.Source, StrictUtf8, leaveOpen: true);
            var json = await reader.ReadToEndAsync(cancellationToken);
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;

            if (root.ValueKind != JsonValueKind.Object)
            {
                return new FileFormatReadResult { Success = false, Error = "JSON catalog envelope must be an object." };
            }

            var propertyNames = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in root.EnumerateObject())
            {
                if (!propertyNames.Add(property.Name))
                {
                    return new FileFormatReadResult
                    {
                        Success = false,
                        Error = $"JSON catalog envelope contains duplicate property '{property.Name}'."
                    };
                }
            }

            if (!root.TryGetProperty("schemaVersion", out var schemaElement) ||
                !schemaElement.ValueKind.Equals(JsonValueKind.String))
            {
                return new FileFormatReadResult
                {
                    Success = false,
                    Error = "JSON catalog payload is missing required 'schemaVersion'."
                };
            }

            var actualSchemaVersion = schemaElement.GetString();
            if (!SchemaVersion.Equals(actualSchemaVersion, StringComparison.Ordinal))
            {
                return new FileFormatReadResult
                {
                    Success = false,
                    Error = $"Unsupported schemaVersion '{actualSchemaVersion}'."
                };
            }

            if (!root.TryGetProperty("payload", out var payloadElement))
            {
                return new FileFormatReadResult
                {
                    Success = false,
                    Error = "JSON catalog payload is missing required 'payload'."
                };
            }

            return new FileFormatReadResult
            {
                Success = true,
                Payload = ReadPayload(root, payloadElement)
            };
        }
        catch (DecoderFallbackException)
        {
            return new FileFormatReadResult
            {
                Success = false,
                Error = "JSON contains invalid UTF-8. Convert the source file to UTF-8 before importing."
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

    private static JsonElement ReadPayload(JsonElement envelope, JsonElement payload)
    {
        if (!envelope.TryGetProperty("catalogScope", out var scope))
        {
            return payload.Clone();
        }

        var fields = payload.ValueKind switch
        {
            JsonValueKind.Array => new Dictionary<string, JsonElement> { ["nodes"] = payload },
            JsonValueKind.Object => payload.EnumerateObject().ToDictionary(property => property.Name, property => property.Value),
            _ => null
        };
        if (fields is null)
        {
            return payload.Clone();
        }

        fields["catalogScope"] = scope;
        return JsonSerializer.SerializeToElement(fields);
    }

    public async Task<FileFormatWriteResult> WriteAsync(FileFormatWriteRequest request,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            var envelope = new Dictionary<string, object?>
            {
                ["schemaVersion"] = SchemaVersion,
                ["payload"] = request.Payload
            };
            await JsonSerializer.SerializeAsync(
                request.Target,
                envelope,
                new JsonSerializerOptions
                {
                    PropertyNamingPolicy = JsonNamingPolicy.CamelCase
                },
                cancellationToken: cancellationToken);
            await request.Target.FlushAsync(cancellationToken);

            return new FileFormatWriteResult
            {
                Success = true
            };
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
