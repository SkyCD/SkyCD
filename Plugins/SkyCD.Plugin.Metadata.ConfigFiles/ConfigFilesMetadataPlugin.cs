using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Capabilities.Media;
using SkyCD.Plugin.Metadata.ConfigFiles.Models;
using SkyCD.Plugin.Metadata.ConfigFiles.Parsing;

namespace SkyCD.Plugin.Metadata.ConfigFiles;

/// <summary>
/// Publishes the structure of a configuration document. Invalid input is <c>Valid = false</c> with an error
/// code and position, and no invented tree.
/// </summary>
public sealed class ConfigFilesMetadataPlugin : IMediaMetadataCapability
{
    private readonly ConfigFilesPluginOptions options;

    public ConfigFilesMetadataPlugin()
        : this(ConfigFilesPluginOptions.Default)
    {
    }

    public ConfigFilesMetadataPlugin(ConfigFilesPluginOptions options)
    {
        this.options = options ?? throw new ArgumentNullException(nameof(options));
    }

    public MediaDescriptor Descriptor =>
        new(ConfigFilesDocumentReader.Extensions, ConfigFilesDocumentReader.MediaTypes, ConfigFilesSchema.Metadata);

    public async Task<MediaExtractionResult> ExtractAsync(
        MediaItem item,
        IMediaSource source,
        IProgress<MediaProgress>? progress,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(item);
        cancellationToken.ThrowIfCancellationRequested();
        var reader = ConfigFilesDocumentReader.Resolve(item);
        if (reader is null)
        {
            return new MediaExtractionResult([]);
        }

        var bytes = await ConfigFilesSourceReader
            .ReadAsync(item, source, options.MaxSourceBytes, cancellationToken)
            .ConfigureAwait(false);
        progress?.Report(new MediaProgress(0.4));

        var facts = bytes.Length == 0
            ? new ConfigFilesFacts
            {
                Format = reader.Format,
                Valid = false,
                ByteLength = 0,
                ErrorCode = "empty"
            }
            : reader.Read(bytes, options, cancellationToken);

        cancellationToken.ThrowIfCancellationRequested();
        progress?.Report(new MediaProgress(1));
        return new MediaExtractionResult(ToValues(facts));
    }

    private List<MediaMetadataValue> ToValues(ConfigFilesFacts facts)
    {
        var values = new List<MediaMetadataValue>
        {
            new(ConfigFilesSchema.Format, MediaMetadataType.Text, Text: facts.Format),
            new(ConfigFilesSchema.Valid, MediaMetadataType.Boolean, Boolean: facts.Valid),
            new(ConfigFilesSchema.ByteLength, MediaMetadataType.Integer, Integer: facts.ByteLength)
        };

        if (!facts.Valid)
        {
            AddText(values, ConfigFilesSchema.ErrorCode, facts.ErrorCode);
            AddInteger(values, ConfigFilesSchema.ErrorLine, facts.ErrorLine);
            AddInteger(values, ConfigFilesSchema.ErrorColumn, facts.ErrorColumn);
            return values;
        }

        if (facts.Format == "toml")
        {
            values.Add(new MediaMetadataValue(ConfigFilesSchema.TableCount, MediaMetadataType.Integer,
                Integer: facts.TableCount));
            values.Add(new MediaMetadataValue(ConfigFilesSchema.ArrayOfTablesCount, MediaMetadataType.Integer,
                Integer: facts.ArrayOfTablesCount));
            values.Add(new MediaMetadataValue(ConfigFilesSchema.KeyCount, MediaMetadataType.Integer,
                Integer: facts.KeyCount));
            values.Add(new MediaMetadataValue(ConfigFilesSchema.MaxDepth, MediaMetadataType.Integer,
                Integer: facts.MaxDepth));
            values.Add(new MediaMetadataValue(ConfigFilesSchema.CommentCount, MediaMetadataType.Integer,
                Integer: facts.CommentCount));
            values.Add(new MediaMetadataValue(ConfigFilesSchema.DuplicateKeyCount, MediaMetadataType.Integer,
                Integer: facts.DuplicateKeyCount));
            AddText(values, ConfigFilesSchema.TopLevelTables, Join(facts.TopLevelTables));
            return values;
        }

        if (facts.Format != "yaml")
        {
            AddInteger(values, ConfigFilesSchema.KeyCount, facts.KeyCount);
            AddInteger(values, ConfigFilesSchema.CommentCount, facts.CommentCount);
            AddInteger(values, ConfigFilesSchema.SectionCount, facts.SectionCount);
            AddInteger(values, ConfigFilesSchema.RuleCount, facts.RuleCount);
            AddText(values, ConfigFilesSchema.TopLevelKeys, Join(facts.TopLevelKeys));
            return values;
        }

        AddText(values, ConfigFilesSchema.FormatVersion, facts.FormatVersion);
        values.Add(new MediaMetadataValue(ConfigFilesSchema.DocumentCount, MediaMetadataType.Integer,
            Integer: facts.DocumentCount));
        values.Add(new MediaMetadataValue(ConfigFilesSchema.MappingCount, MediaMetadataType.Integer,
            Integer: facts.MappingCount));
        values.Add(new MediaMetadataValue(ConfigFilesSchema.SequenceCount, MediaMetadataType.Integer,
            Integer: facts.SequenceCount));
        values.Add(new MediaMetadataValue(ConfigFilesSchema.ScalarCount, MediaMetadataType.Integer,
            Integer: facts.ScalarCount));
        values.Add(new MediaMetadataValue(ConfigFilesSchema.MaxDepth, MediaMetadataType.Integer,
            Integer: facts.MaxDepth));
        values.Add(new MediaMetadataValue(ConfigFilesSchema.AnchorCount, MediaMetadataType.Integer,
            Integer: facts.AnchorCount));
        values.Add(new MediaMetadataValue(ConfigFilesSchema.AliasCount, MediaMetadataType.Integer,
            Integer: facts.AliasCount));
        values.Add(new MediaMetadataValue(ConfigFilesSchema.MergeKeyCount, MediaMetadataType.Integer,
            Integer: facts.MergeKeyCount));
        values.Add(new MediaMetadataValue(ConfigFilesSchema.CommentCount, MediaMetadataType.Integer,
            Integer: facts.CommentCount));
        values.Add(new MediaMetadataValue(ConfigFilesSchema.DuplicateKeyCount, MediaMetadataType.Integer,
            Integer: facts.DuplicateKeyCount));
        AddText(values, ConfigFilesSchema.TopLevelKeys, Join(facts.TopLevelKeys));
        return values;
    }

    private void AddText(List<MediaMetadataValue> values, string key, string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        var value = text.Trim();
        if (value.Length > options.MaxMetadataValueCharacters)
        {
            value = value[..options.MaxMetadataValueCharacters];
        }

        values.Add(new MediaMetadataValue(key, MediaMetadataType.Text, Text: value));
    }

    private static void AddInteger(List<MediaMetadataValue> values, string key, int? number)
    {
        if (number is { } value)
        {
            values.Add(new MediaMetadataValue(key, MediaMetadataType.Integer, Integer: value));
        }
    }

    private string? Join(IReadOnlyList<string> names)
    {
        if (names.Count == 0)
        {
            return null;
        }

        return string.Join(", ", names);
    }
}
