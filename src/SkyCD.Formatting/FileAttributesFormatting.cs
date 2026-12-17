using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace SkyCD.Formatting;

/// <summary>
/// Renders Windows file-attribute bitmasks as readable flag names.
/// Uses an explicit bit-to-name table because <see cref="System.IO.FileAttributes"/>
/// does not define the Windows-only flags (Pinned, Unpinned, recall bits, strictly
/// sequential): when any undefined bit is set, <c>Enum.ToString()</c> returns the
/// plain decimal number for the whole mask.
/// </summary>
public static class FileAttributesFormatting
{
    private static readonly (uint Mask, string LocalizationKey, string EnglishName)[] Flags =
    [
        (0x00000001, "core.column.values.attribute_read_only", "Read-only"),
        (0x00000002, "core.column.values.attribute_hidden", "Hidden"),
        (0x00000004, "core.column.values.attribute_system", "System"),
        (0x00000010, "core.column.values.attribute_directory", "Directory"),
        (0x00000020, "core.column.values.attribute_archive", "Archive"),
        (0x00000040, "core.column.values.attribute_device", "Device"),
        (0x00000080, "core.column.values.attribute_normal", "Normal"),
        (0x00000100, "core.column.values.attribute_temporary", "Temporary"),
        (0x00000200, "core.column.values.attribute_sparse_file", "Sparse file"),
        (0x00000400, "core.column.values.attribute_reparse_point", "Reparse point"),
        (0x00000800, "core.column.values.attribute_compressed", "Compressed"),
        (0x00001000, "core.column.values.attribute_offline", "Offline"),
        (0x00002000, "core.column.values.attribute_not_content_indexed", "Not content indexed"),
        (0x00004000, "core.column.values.attribute_encrypted", "Encrypted"),
        (0x00008000, "core.column.values.attribute_integrity_stream", "Integrity stream"),
        (0x00020000, "core.column.values.attribute_no_scrub_data", "No scrub data"),
        (0x00040000, "core.column.values.attribute_recall_on_open", "Recall on open"),
        (0x00080000, "core.column.values.attribute_pinned", "Pinned"),
        (0x00100000, "core.column.values.attribute_unpinned", "Unpinned"),
        (0x00200000, "core.column.values.attribute_strictly_sequential", "Strictly sequential"),
        (0x00400000, "core.column.values.attribute_recall_on_data_access", "Recall on data access"),
    ];

    /// <summary>
    /// Reads an attribute bitmask from a stored property value: any integral CLR
    /// value, a <see cref="System.IO.FileAttributes"/> enum value, or a decimal string.
    /// Readable text (for example "ReadOnly, Archive") is not a mask and returns false.
    /// </summary>
    public static bool TryGetMask(object? value, out uint mask)
    {
        switch (value)
        {
            case null:
                mask = 0;
                return false;
            case uint parsed:
                mask = parsed;
                return true;
            case int integer:
                mask = unchecked((uint)integer);
                return true;
            case ulong wide:
                mask = unchecked((uint)wide);
                return true;
            case long big:
                mask = unchecked((uint)big);
                return true;
            case ushort shortMask:
                mask = shortMask;
                return true;
            case short shortValue:
                mask = unchecked((uint)shortValue);
                return true;
            case byte byteMask:
                mask = byteMask;
                return true;
            case sbyte signedByte:
                mask = unchecked((uint)signedByte);
                return true;
            case Enum attributes:
                mask = unchecked((uint)Convert.ToInt64(attributes, CultureInfo.InvariantCulture));
                return true;
            case string text:
                var trimmed = text.Trim();
                if (trimmed.Length > 0 &&
                    trimmed.All(char.IsAsciiDigit) &&
                    ulong.TryParse(trimmed, NumberStyles.None, CultureInfo.InvariantCulture, out var digits))
                {
                    mask = unchecked((uint)digits);
                    return true;
                }

                mask = 0;
                return false;
            default:
                mask = 0;
                return false;
        }
    }

    /// <summary>
    /// Formats a mask as a comma-separated list of flag names in ascending bit order.
    /// <paramref name="resolveName"/> maps a canonical localization key (for example
    /// "core.column.values.attribute_archive") to localized text, or returns null to keep the English name.
    /// A zero mask renders as the localized "None" name; undefined leftover bits are
    /// appended as a hex remainder so no information is silently lost.
    /// </summary>
    public static string FormatFileAttributes(uint mask, Func<string, string?> resolveName)
    {
        ArgumentNullException.ThrowIfNull(resolveName);

        if (mask == 0)
        {
            return resolveName("core.column.values.attribute_none") ?? "None";
        }

        var names = new List<string>();
        var remainder = mask;
        foreach (var (bit, localizationKey, englishName) in Flags)
        {
            if ((mask & bit) != 0)
            {
                names.Add(resolveName(localizationKey) ?? englishName);
                remainder &= ~bit;
            }
        }

        if (remainder != 0)
        {
            names.Add("0x" + remainder.ToString("X", CultureInfo.InvariantCulture));
        }

        return string.Join(", ", names);
    }
}
