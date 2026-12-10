using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using SkyCD.Plugin.Feature.GenDesc.Models;
using SkyCD.SDK.Capabilities.Catalog;

namespace SkyCD.Plugin.Feature.GenDesc.Rendering;

/// <summary>
/// One catalog entry reduced to what a template may read: the entry's stored property keys and values, plus
/// its <c>Name</c> and <c>Size</c> catalog columns. No host aliases are synthesized and no media-cache
/// metadata is merged, so a template variable renders only when the entry stores that property. The file
/// name, extension and MIME type are resolved here for template selection only.
/// </summary>
public sealed record GenDescEntryContext(
    string FileName,
    string Extension,
    string MimeType,
    IReadOnlyDictionary<string, string> Properties)
{
    private const string MimeTypePropertyKey = "mimetype";
    private const string ContentTypePropertyKey = "ContentType";
    private const string NamePropertyKey = "Name";
    private const string SizePropertyKey = "Size";

    /// <summary>Binds a catalog record's stored properties directly as template variables.</summary>
    public static GenDescEntryContext FromRecord(CatalogRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        var properties = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in record.Properties)
        {
            Add(properties, key, FormatValue(value));
        }

        // Name and Size are catalog columns that carry the same keys the scanner stores. A stored property
        // wins; the column fills the gap for a scan that omitted extended file info.
        if (!properties.ContainsKey(NamePropertyKey))
        {
            Add(properties, NamePropertyKey, record.Name);
        }

        if (!properties.ContainsKey(SizePropertyKey) && record.Size > 0)
        {
            Add(properties, SizePropertyKey, record.Size.ToString(CultureInfo.InvariantCulture));
        }

        var extension = ExtensionOf(record.Name);
        return new GenDescEntryContext(record.Name, extension, ResolveMimeType(properties, extension), properties);
    }

    /// <summary>Builds a context for a plain file path, used by the CLI where no catalog is open.</summary>
    public static GenDescEntryContext FromFile(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        var file = new FileInfo(filePath);
        if (!file.Exists)
        {
            throw new FileNotFoundException($"The file '{filePath}' does not exist.", filePath);
        }

        var extension = ExtensionOf(file.Name);
        var properties = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [NamePropertyKey] = file.Name,
            [SizePropertyKey] = file.Length.ToString(CultureInfo.InvariantCulture),
            ["FullName"] = file.FullName,
            ["LastWriteTime"] = file.LastWriteTime.ToString("O", CultureInfo.InvariantCulture),
            ["LastAccessTime"] = file.LastAccessTime.ToString("O", CultureInfo.InvariantCulture),
            ["CreationTime"] = file.CreationTime.ToString("O", CultureInfo.InvariantCulture),
            ["IsReadOnly"] = file.IsReadOnly.ToString(),
            ["Attributes"] = file.Attributes.ToString()
        };
        var mimeType = GenDescCategory.MimeFromExtension(extension);
        properties[ContentTypePropertyKey] = mimeType;
        properties[MimeTypePropertyKey] = mimeType;
        return new GenDescEntryContext(file.Name, extension, mimeType, properties);
    }

    /// <summary>Overrides the resolved MIME type when the caller pins one, keeping the stored key in sync.</summary>
    public GenDescEntryContext WithMimeType(string? mimeType)
    {
        if (string.IsNullOrWhiteSpace(mimeType))
        {
            return this;
        }

        var properties = new Dictionary<string, string>(Properties, StringComparer.OrdinalIgnoreCase)
        {
            [MimeTypePropertyKey] = mimeType.Trim()
        };
        return this with { MimeType = mimeType.Trim(), Properties = properties };
    }

    /// <summary>Overrides or adds stored property values, used by the CLI <c>--fact</c> option.</summary>
    public GenDescEntryContext WithProperties(IReadOnlyDictionary<string, string> overrides)
    {
        var properties = new Dictionary<string, string>(Properties, StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in overrides)
        {
            properties[key] = value;
        }

        return this with { Properties = properties };
    }

    private static string ResolveMimeType(IReadOnlyDictionary<string, string> properties, string extension)
    {
        foreach (var key in new[] { MimeTypePropertyKey, ContentTypePropertyKey })
        {
            if (properties.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value))
            {
                return value.Trim();
            }
        }

        return GenDescCategory.MimeFromExtension(extension);
    }

    private static void Add(Dictionary<string, string> properties, string key, string? value)
    {
        if (string.IsNullOrWhiteSpace(key) || string.IsNullOrWhiteSpace(value))
        {
            return;
        }

        var trimmed = value.Trim();
        properties[key] = trimmed.Length > 4000 ? trimmed[..4000] : trimmed;
    }

    private static string ExtensionOf(string fileName)
    {
        var extension = Path.GetExtension(fileName);
        return extension.Length == 0 ? string.Empty : extension.ToLowerInvariant();
    }

    private static string? FormatValue(object? value) => value switch
    {
        null => null,
        string text => text,
        bool boolean => boolean ? "true" : "false",
        IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString()
    };
}
