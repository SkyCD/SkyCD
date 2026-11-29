using System;
using System.Linq;
using System.Text.Json;
using System.Threading;
using SkyCD.Plugin.Metadata.ConfigFiles.Models;

namespace SkyCD.Plugin.Metadata.ConfigFiles.Parsing;

internal sealed class JsonFormatReader(bool allowComments = false) : IConfigFormatReader
{
    public string Format => allowComments ? "jsonc" : "json";

    public ConfigFilesFacts Read(byte[] bytes, ConfigFilesPluginOptions options, CancellationToken cancellationToken)
    {
        ReadOnlyMemory<byte> source = bytes;
        if (source.Span.StartsWith("\uFEFF"u8))
        {
            source = source[3..];
        }

        try
        {
            using var document = JsonDocument.Parse(source, new JsonDocumentOptions
            {
                CommentHandling = allowComments ? JsonCommentHandling.Skip : JsonCommentHandling.Disallow,
                AllowTrailingCommas = allowComments
            });
            cancellationToken.ThrowIfCancellationRequested();
            var root = document.RootElement;
            return new ConfigFilesFacts
            {
                Format = Format,
                Valid = true,
                ByteLength = bytes.LongLength,
                KeyCount = root.ValueKind == JsonValueKind.Object ? root.EnumerateObject().Count() : 0,
                TopLevelKeys = root.ValueKind == JsonValueKind.Object
                    ? root.EnumerateObject().Take(options.MaxTopLevelNames).Select(property => property.Name).ToArray()
                    : []
            };
        }
        catch (JsonException exception)
        {
            return ConfigFilesDocumentReader.Invalid(Format, bytes.LongLength, "invalid",
                (int)(exception.LineNumber.GetValueOrDefault() + 1),
                (int)(exception.BytePositionInLine.GetValueOrDefault() + 1));
        }
    }
}
