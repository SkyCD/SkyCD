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

namespace SkyCD.Presentation.MenuItems.Edit;

internal sealed class UndoMenuAction(ILocalizationService localizer, MainWindowViewModel window)
    : BuiltInMenuItem("skycd.undo", TextKeys.Undo, localizer)
{
    public override bool CanExecuteInMenu => window.CanUndo;
    public override string? Description => Localizer.Get("core.menu.commands.undo");
    public override string? InputGesture => OperatingSystem.IsMacOS() ? "Meta+Z" : "Ctrl+Z";

    public override Task<bool> IsEnabledAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection) =>
        Task.FromResult(CanExecuteInMenu);

    public override Task ExecuteAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!CanExecuteInMenu) return Task.CompletedTask;

        return RunAsync();
    }
    internal async Task RunAsync()
    {
        if (window.UndoManager?.CanUndo != true)
        {
            return;
        }

        var actionName = window.UndoManager.UndoActionName;
        var selectedIds = window.GetSelectedBrowserItems().Select(item => item.Id).ToHashSet(StringComparer.Ordinal);
        try
        {
            await window.UndoManager.UndoAsync();
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // The history has already put the action back on the undo stack, so state is consistent; what
            // must not happen is an exception escaping a command into the dispatcher.
            window.UpdateUndoRedoState();
            window.StatusText = Localizer.Format(TextKeys.UndoFailed, PresentationExceptionText.Describe(exception));
            return;
        }

        // Rebind the logical selection to fresh repository instances after replay.
        window.SelectedBrowserItem = null;
        window.SelectedBrowserItems = new List<CatalogDocument>();

        window.UpdateUndoRedoState();
        window.RefreshTreeNodes();
        window.RevealRestoredTreeNode();
        window.RefreshBrowserItemsForSelection();
        window.RestoreHistorySelection(selectedIds);

        window.IsDirtyDocument = window.UndoManager.IsDirty;
        window.NotifyLiveSourceFoldersChanged();
        window.ShowTransientStatus(Localizer.Format(TextKeys.UndoCompleted, actionName ?? string.Empty));
    }
}
