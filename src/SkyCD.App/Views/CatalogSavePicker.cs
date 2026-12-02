using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Platform.Storage;
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.SDK.Capabilities.FileFormats;

namespace SkyCD.App.Views;

/// <summary>
/// Builds the Save/Save As picker from the file-format manager the readiness guard returns, so the
/// dialog never lists the empty host-container manager held before the plugin runtime is synchronised.
/// </summary>
internal static class CatalogSavePicker
{
    public static FilePickerSaveOptions? Create(
        Func<FileFormatManager> ensureFileFormatManager,
        string title,
        string? allFilesLabel,
        out IReadOnlyList<FileFormatDescriptor> saveFormats)
    {
        var manager = ensureFileFormatManager();
        var filters = manager.GetSaveFilters(out saveFormats);
        if (saveFormats.Count == 0)
        {
            return null;
        }

        var defaultExtension = saveFormats.Any(format => format.FormatId == "skycd-json")
            ? "json"
            : saveFormats.SelectMany(format => format.Extensions)
                .Select(extension => extension.Trim().TrimStart('.'))
                .FirstOrDefault(extension => !string.IsNullOrWhiteSpace(extension)) ?? "scd";

        return new FilePickerSaveOptions
        {
            Title = title,
            SuggestedFileName = $"catalog.{defaultExtension}",
            DefaultExtension = defaultExtension,
            FileTypeChoices = filters
                .ToFilePickerTypes(allSupportedFilesLabel: null, allFilesLabel: allFilesLabel)
        };
    }

    public static string? ResolveSelectedFormatId(FilePickerSaveOptions options,
        IReadOnlyList<FileFormatDescriptor> formats, FilePickerFileType? selectedFileType)
    {
        if (selectedFileType is null)
        {
            return null;
        }

        var index = options.FileTypeChoices?.ToList().IndexOf(selectedFileType) ?? -1;
        return index >= 0 && index < formats.Count ? formats[index].FormatId : null;
    }
}
