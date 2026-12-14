using SkyCD.Presentation.Localization;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using SkyCD.Presentation.Sources;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.ViewModels;

/// <summary>
/// Edits the alternate volume roots a cataloged entry is retried against when its original source is
/// missing. The original root is read-only; only the alternate rows are collected and persisted.
/// </summary>
public sealed partial class SourcePathsDialogViewModel : ObservableObject
{
    private const int MinimumRows = 4;

    public SourcePathsDialogViewModel(
        string itemName,
        string volumeName,
        string? originalSourcePath,
        IReadOnlyList<string> alternateSourcePaths,
        IReadOnlyList<string> attemptedPaths)
    {
        ItemName = itemName ?? throw new ArgumentNullException(nameof(itemName));
        VolumeName = volumeName ?? string.Empty;
        OriginalSourcePath = originalSourcePath;
        AttemptedPaths = attemptedPaths ?? [];

        foreach (var path in alternateSourcePaths ?? [])
        {
            Paths.Add(new SourcePathRowViewModel { Path = path });
        }

        while (Paths.Count < MinimumRows)
        {
            Paths.Add(new SourcePathRowViewModel());
        }
    }

    public string ItemName { get; }

    public string VolumeName { get; }

    public string? OriginalSourcePath { get; }

    /// <summary>Every path that was tried, so the host can explain the miss before offering new roots.</summary>
    public IReadOnlyList<string> AttemptedPaths { get; }

    public ObservableCollection<SourcePathRowViewModel> Paths { get; } = [];

    public string Title => LocalizationService.Current.Format(AppUiKeys.AdditionalSourcePathsTitle, VolumeName);

    public string OriginalSourceDisplay => string.IsNullOrWhiteSpace(OriginalSourcePath)
        ? LocalizationService.Current.Get(AppUiKeys.OriginalSourcePathUnknown)
        : OriginalSourcePath;

    /// <summary>
    /// Collects the non-empty rows. A relative path is rejected here, before anything is persisted or
    /// opened, because every root must be an absolute folder.
    /// </summary>
    public bool TryCollectPaths(out IReadOnlyList<string> paths)
    {
        var collected = new List<string>();
        var seen = new HashSet<string>(
            OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        var hasInvalidPath = false;
        foreach (var row in Paths)
        {
            var trimmed = row.Path?.Trim() ?? string.Empty;
            if (trimmed.Length == 0)
            {
                row.ValidationMessage = null;
                continue;
            }

            if (!OriginalLocationService.IsLocalFullPath(trimmed))
            {
                row.ValidationMessage = LocalizationService.Current.Format(AppUiKeys.SourcePathMustBeAbsolute, trimmed);
                hasInvalidPath = true;
                continue;
            }

            row.ValidationMessage = null;
            var normalized = Path.TrimEndingDirectorySeparator(Path.GetFullPath(trimmed));
            if (string.Equals(normalized, OriginalSourcePath,
                    OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
            {
                continue;
            }

            if (seen.Add(normalized))
            {
                collected.Add(normalized);
            }
        }

        paths = hasInvalidPath ? [] : collected;
        return !hasInvalidPath;
    }
}
