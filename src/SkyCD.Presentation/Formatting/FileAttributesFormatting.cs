using System;
using System.Collections.Generic;
using System.Globalization;
using SkyCD.IO.FileSystem.Enums;

namespace SkyCD.Presentation.Formatting;

/// <summary>
/// Renders file-attribute flags as readable localized names.
/// Parsing stored values and the flags enum live in <c>SkyCD.IO.FileSystem</c>.
/// </summary>
internal static class FileAttributesFormatting
{
    private static readonly (FileAttributes Flag, string LocalizationKey, string EnglishName)[] Flags =
    [
        (FileAttributes.ReadOnly, "core.column.values.attribute_read_only", "Read-only"),
        (FileAttributes.Hidden, "core.column.values.attribute_hidden", "Hidden"),
        (FileAttributes.System, "core.column.values.attribute_system", "System"),
        (FileAttributes.Directory, "core.column.values.attribute_directory", "Directory"),
        (FileAttributes.Archive, "core.column.values.attribute_archive", "Archive"),
        (FileAttributes.Device, "core.column.values.attribute_device", "Device"),
        (FileAttributes.Normal, "core.column.values.attribute_normal", "Normal"),
        (FileAttributes.Temporary, "core.column.values.attribute_temporary", "Temporary"),
        (FileAttributes.SparseFile, "core.column.values.attribute_sparse_file", "Sparse file"),
        (FileAttributes.ReparsePoint, "core.column.values.attribute_reparse_point", "Reparse point"),
        (FileAttributes.Compressed, "core.column.values.attribute_compressed", "Compressed"),
        (FileAttributes.Offline, "core.column.values.attribute_offline", "Offline"),
        (FileAttributes.NotContentIndexed, "core.column.values.attribute_not_content_indexed", "Not content indexed"),
        (FileAttributes.Encrypted, "core.column.values.attribute_encrypted", "Encrypted"),
        (FileAttributes.IntegrityStream, "core.column.values.attribute_integrity_stream", "Integrity stream"),
        (FileAttributes.NoScrubData, "core.column.values.attribute_no_scrub_data", "No scrub data"),
        (FileAttributes.RecallOnOpen, "core.column.values.attribute_recall_on_open", "Recall on open"),
        (FileAttributes.Pinned, "core.column.values.attribute_pinned", "Pinned"),
        (FileAttributes.Unpinned, "core.column.values.attribute_unpinned", "Unpinned"),
        (FileAttributes.StrictlySequential, "core.column.values.attribute_strictly_sequential", "Strictly sequential"),
        (FileAttributes.RecallOnDataAccess, "core.column.values.attribute_recall_on_data_access", "Recall on data access"),
        (FileAttributes.Executable, "core.column.values.attribute_executable", "Executable"),
        (FileAttributes.SymbolicLink, "core.column.values.attribute_symbolic_link", "Symbolic link"),
        (FileAttributes.Immutable, "core.column.values.attribute_immutable", "Immutable"),
        (FileAttributes.AppendOnly, "core.column.values.attribute_append_only", "Append-only"),
        (FileAttributes.SetUserId, "core.column.values.attribute_set_user_id", "Set user ID"),
        (FileAttributes.SetGroupId, "core.column.values.attribute_set_group_id", "Set group ID"),
        (FileAttributes.StickyBit, "core.column.values.attribute_sticky_bit", "Sticky bit"),
    ];

    /// <summary>
    /// Formats flags as a comma-separated list of names in ascending bit order.
    /// <paramref name="resolveName"/> maps a canonical localization key (for example
    /// "core.column.values.attribute_archive") to localized text, or returns null to keep the English name.
    /// A zero mask renders as the localized "None" name; undefined leftover bits are
    /// appended as a hex remainder so no information is silently lost.
    /// </summary>
    public static string FormatFileAttributes(FileAttributes attributes, Func<string, string?> resolveName)
    {
        ArgumentNullException.ThrowIfNull(resolveName);

        var mask = (ulong)attributes;
        if (mask == 0)
        {
            return resolveName("core.column.values.attribute_none") ?? "None";
        }

        var names = new List<string>();
        var remainder = mask;
        foreach (var (flag, localizationKey, englishName) in Flags)
        {
            var bit = (ulong)flag;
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
