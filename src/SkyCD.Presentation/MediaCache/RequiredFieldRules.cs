using KnownPropertyKeys = SkyCD.SDK.Properties.KnownPropertyKeys;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SkyCD.Documents;

namespace SkyCD.Presentation.MediaCache;

public sealed class RequiredFieldRules
{
    private static readonly HashSet<string> ScannerFieldNames = new(StringComparer.OrdinalIgnoreCase)
    {
        KnownPropertyKeys.Name,
        KnownPropertyKeys.Size,
        KnownPropertyKeys.LastWriteTime,
        KnownPropertyKeys.LastAccessTime,
        KnownPropertyKeys.CreationTime,
        "IsReadOnly",
        KnownPropertyKeys.Attributes,
        KnownPropertyKeys.FullName,
        KnownPropertyKeys.RealDirectoryFullName,
        KnownPropertyKeys.RealDirectoryName,
        KnownPropertyKeys.VolumeLabel,
        "VolumeSerialNumber",
        KnownPropertyKeys.RootDirectory,
        KnownPropertyKeys.AvailableFreeSpace,
        KnownPropertyKeys.TotalFreeSpace,
        KnownPropertyKeys.TotalSize,
        KnownPropertyKeys.DriveType,
        KnownPropertyKeys.DriveFormat,
        KnownPropertyKeys.MimeType,
        KnownPropertyKeys.Icon,
        "ContentsState",
        "ScanErrorSummary"
    };

    private readonly Dictionary<string, string[]> rules = new(StringComparer.OrdinalIgnoreCase);
    private readonly MimeTypeRegistry? mimeTypes;

    public RequiredFieldRules(IEnumerable<RequiredFieldRuleDocument>? configured = null,
        MimeTypeRegistry? mimeTypes = null)
    {
        this.mimeTypes = mimeTypes;
        foreach (var rule in configured ?? CreateDefaults())
        {
            if (NormalizeFileType(rule.FileType) is { } type)
            {
                rules[type] = rule.Fields.Select(field => field.Trim())
                    .Where(IsEditableField)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToArray();
            }
        }
    }

    /// <summary>
    /// Property names the required-fields editor always offers. Custom properties are merged in by the
    /// caller because only the catalog knows them; every name here passes <see cref="IsEditableField"/>.
    /// </summary>
    public static IReadOnlyList<string> BuiltInFields { get; } =
    [
        "Album", "Artist", "Author", "Comments", "Description", "Genre", "Rating", "Tags", "Title"
    ];

    /// <summary>Sorted editor choices: the built-in names plus every editable name contributed by the caller.</summary>
    public static IReadOnlyList<string> EditableFieldChoices(IEnumerable<string>? extraFields) =>
        BuiltInFields
            .Concat((extraFields ?? []).Select(static field => field?.Trim() ?? string.Empty))
            .Where(IsEditableField)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(static field => field, StringComparer.OrdinalIgnoreCase)
            .ToArray();

    public static List<RequiredFieldRuleDocument> CreateDefaults() =>
    [
        new() { FileType = "*/*", Fields = ["Description"] },
        new() { FileType = "video/*", Fields = ["Title", "Genre", "Description"] },
        new() { FileType = "audio/*", Fields = ["Title", "Artist", "Album", "Genre", "Description"] },
        new() { FileType = "image/*", Fields = ["Title", "Description"] },
        new() { FileType = "application/pdf", Fields = ["Title", "Author", "Description"] },
        new() { FileType = "application/epub+zip", Fields = ["Title", "Author", "Description"] }
    ];

    public IReadOnlyList<string> ForFile(CatalogDocument entry) => ForMimeType(ResolveFileType(entry));

    internal string? ResolveFileType(CatalogDocument entry)
    {
        entry.Properties.TryGetValue(KnownPropertyKeys.MimeType, out var storedType);
        var extension = Path.GetExtension(entry.Name);
        return MimeTypeRegistry.NormalizeMimeType(storedType?.ToString()) ??
            mimeTypes?.ResolveConfiguredExtension(extension) ??
            FileMimeTypeResolver.FromExtension(extension) ??
            mimeTypes?.ResolveExtension(extension);
    }

    internal IReadOnlyList<string> ForMimeType(string? type)
    {
        if (type is not null)
        {
            if (rules.TryGetValue(type, out var fields))
            {
                return fields;
            }

            var separator = type.IndexOf('/');
            if (separator > 0 && rules.TryGetValue(type[..separator] + "/*", out fields))
            {
                return fields;
            }
        }

        return rules.TryGetValue("*/*", out var fallback) ? fallback : [];
    }

    internal static string? NormalizeFileType(string value)
    {
        var type = value.Trim();
        if (type == "*/*")
        {
            return type;
        }

        if (type.EndsWith("/*", StringComparison.Ordinal))
        {
            var family = MimeTypeRegistry.NormalizeMimeType(type[..^1] + "octet-stream");
            return family is null ? null : family[..family.IndexOf('/')] + "/*";
        }

        return MimeTypeRegistry.NormalizeMimeType(type);
    }

    internal static bool IsEditableField(string field) =>
        !string.IsNullOrWhiteSpace(field) &&
        !field.Equals("Status", StringComparison.OrdinalIgnoreCase) &&
        !field.Equals("LocationId", StringComparison.OrdinalIgnoreCase) &&
        !field.Equals(KnownPropertyKeys.ItemLocation, StringComparison.OrdinalIgnoreCase) &&
        !ScannerFieldNames.Contains(field);
}
