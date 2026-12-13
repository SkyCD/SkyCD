using SkyCD.Presentation.Localization;
using System;
using System.Collections.Generic;
using System.Linq;
using CommunityToolkit.Mvvm.Input;
using SkyCD.Documents;
using SkyCD.Documents.Enum;
using SkyCD.Presentation.Sources;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.ViewModels;

public partial class MainWindowViewModel
{
    public event EventHandler<SourcePathsDialogRequestedEventArgs>? SourcePathsRequested;

    /// <summary>
    /// Resolves a cataloged entry back to its recorded or alternate source. Replaceable so tests can
    /// drive existence checks and the shell launch without touching the real file system.
    /// </summary>
    public OriginalLocationService OriginalLocations { get; set; } = new();

    [RelayCommand(CanExecute = nameof(CanOpenFromOriginalLocation))]
    private void OpenFromOriginalLocation()
    {
        if (GetOriginalLocationEntry() is not { } entry)
        {
            return;
        }

        var attempt = OriginalLocations.Open(entry, GetAllCatalogEntries());
        if (attempt.Status is OriginalLocationStatus.Missing or OriginalLocationStatus.NoSourcePath)
        {
            RequestSourcePaths(attempt.Target);
            return;
        }

        ShowOriginalLocationResult(attempt);
    }

    // Menu construction evaluates this command, so it must not read the catalog: resolution is deferred
    // to execution, where a missing or remote source is handled by the source-path dialog.
    private bool CanOpenFromOriginalLocation() => GetOriginalLocationEntry() is not null;

    private MainMenuItemViewModel BuildOpenFromOriginalLocationMenuItem() => new()
    {
        Key = "open_from_original_location",
        Header = LocalizationService.Current.Get(AppUiKeys.OpenFromOriginalLocation),
        IsEnabled = CanOpenFromOriginalLocation(),
        Command = OpenFromOriginalLocationCommand
    };

    private CatalogDocument? GetOriginalLocationEntry()
    {
        if (isDisposed || IsCatalogLoading)
        {
            return null;
        }

        var document = ActivePane == ActivePane.Tree ? GetSelectedTreeDocument() : SelectedBrowserItem;
        if (ActivePane != ActivePane.Tree && SelectedBrowserItems.Count > 1)
        {
            return null;
        }

        return document is not null &&
               document.Type is CatalogDocumentType.File or CatalogDocumentType.Media or CatalogDocumentType.Folder
            ? document
            : null;
    }

    private void RequestSourcePaths(OriginalLocationTarget target)
    {
        if (SourcePathsRequested is null)
        {
            ShowOriginalLocationResult(new OriginalLocationAttempt(
                target.Candidates.Count == 0 ? OriginalLocationStatus.NoSourcePath : OriginalLocationStatus.Missing,
                target, null, null));
            return;
        }

        var dialog = new SourcePathsDialogViewModel(
            target.Entry.Name,
            target.Root.Name,
            target.OriginalSourcePath,
            OriginalLocationService.ReadAlternateSourcePaths(target.Root),
            target.Candidates.Select(candidate => candidate.FullPath).ToArray());
        SourcePathsRequested.Invoke(this, new SourcePathsDialogRequestedEventArgs
        {
            Dialog = dialog,
            Complete = (accepted, paths) => CompleteSourcePaths(target.Entry.Id, target.Root.Id, accepted, paths)
        });
    }

    private void CompleteSourcePaths(string entryId, string rootId, bool accepted, IReadOnlyList<string> paths)
    {
        if (!accepted)
        {
            return;
        }

        if (FindCatalogDocument(rootId) is { } root)
        {
            var normalized = OriginalLocationService.NormalizeSourcePaths(paths);
            if (!OriginalLocationService.ReadAlternateSourcePaths(root).SequenceEqual(normalized,
                    StringComparer.Ordinal))
            {
                PersistCatalogDocument(OriginalLocationService.WithAlternateSourcePaths(root, normalized));
                MarkCatalogEdited(isUndoRecorded: false);
            }
        }

        if (FindCatalogDocument(entryId) is not { } entry)
        {
            return;
        }

        ShowOriginalLocationResult(OriginalLocations.Open(entry, GetAllCatalogEntries()));
    }

    private void ShowOriginalLocationResult(OriginalLocationAttempt attempt)
    {
        var name = attempt.Target.Entry.Name;
        switch (attempt.Status)
        {
            case OriginalLocationStatus.Opened:
                ShowTransientStatus(LocalizationService.Current.Format(AppUiKeys.OpenedFromOriginalLocation, name));
                break;
            case OriginalLocationStatus.NoSourcePath:
                StatusText = LocalizationService.Current.Format(AppUiKeys.OpenFromOriginalLocationNoSourceStatus, name);
                break;
            case OriginalLocationStatus.Missing:
                StatusText = LocalizationService.Current.Format(AppUiKeys.OpenFromOriginalLocationMissing, name);
                break;
            case OriginalLocationStatus.AccessDenied:
                StatusText = LocalizationService.Current.Format(AppUiKeys.OpenFromOriginalLocationAccessDenied, name);
                break;
            default:
                StatusText = LocalizationService.Current.Format(AppUiKeys.OpenFromOriginalLocationFailed, name,
                    attempt.ErrorMessage ?? string.Empty);
                break;
        }
    }
}
