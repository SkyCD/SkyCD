using SkyCD.Presentation.Toolbars;
using SkyCD.Presentation.Icons;
using System.Linq;
using SkyCD.Documents;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.Database.Catalog.Items;
using SkyCD.Presentation.Localization;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.UserInterfaceCommands.Edit;

[ToolbarCategory(AppUiKeys.EditMenu, 4)]
internal sealed class UndoCommand(ILocalizationService localizer, MainWindowViewModel catalogViewModel)
    : BuiltInMenuAndToolbarCommand(UndoCommand.Id, TextKeys.Undo, "Edit", localizer,
        BuiltInToolbarArtwork.Undo)
{
    internal const string Id = "skycd.undo";

    public override bool CanExecuteInMenu => catalogViewModel.CanUndo;
    public override string? Description => Localizer.Get("core.menu.commands.undo");
    public override string? InputGesture => OperatingSystem.IsMacOS() ? "Meta+Z" : "Ctrl+Z";

    public override Task ExecuteAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!CanExecuteInMenu) return Task.CompletedTask;

        return UndoLastEditAsync();
    }

    public override Task<bool> IsEnabledAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection) =>
        Task.FromResult(CanExecuteInMenu);

    internal async Task UndoLastEditAsync()
    {
        if (catalogViewModel.UndoManager?.CanUndo != true)
        {
            return;
        }

        var actionName = catalogViewModel.UndoManager.UndoActionName;
        var selectedIds = catalogViewModel.GetSelectedBrowserItems().Select(item => item.Id).ToHashSet(StringComparer.Ordinal);
        try
        {
            await catalogViewModel.UndoManager.UndoAsync();
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // The history has already put the action back on the undo stack, so state is consistent; what
            // must not happen is an exception escaping a command into the dispatcher.
            catalogViewModel.UpdateUndoRedoState();
            catalogViewModel.StatusText = Localizer.Format(TextKeys.UndoFailed, PresentationExceptionText.Describe(exception));
            return;
        }

        // Rebind the logical selection to fresh repository instances after replay.
        catalogViewModel.SelectedBrowserItem = null;
        catalogViewModel.SelectedBrowserItems = new List<CatalogDocument>();

        catalogViewModel.UpdateUndoRedoState();
        catalogViewModel.RefreshTreeNodes();
        catalogViewModel.RevealRestoredTreeNode();
        catalogViewModel.RefreshBrowserItemsForSelection();
        catalogViewModel.RestoreHistorySelection(selectedIds);

        catalogViewModel.IsDirtyDocument = catalogViewModel.UndoManager.IsDirty;
        catalogViewModel.NotifyLiveSourceFoldersChanged();
        catalogViewModel.ShowTransientStatus(Localizer.Format(TextKeys.UndoCompleted, actionName ?? string.Empty));
    }
}
