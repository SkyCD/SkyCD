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

internal sealed class RedoMenuAction(ILocalizationService localizer, MainWindowViewModel window)
    : BuiltInMenuItem("skycd.redo", TextKeys.Redo, localizer)
{
    public override bool CanExecuteInMenu => window.CanRedo;
    public override string? Description => Localizer.Get("core.menu.commands.redo");
    public override string? InputGesture => OperatingSystem.IsMacOS() ? "Meta+Shift+Z" : "Ctrl+Y";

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
        if (window.UndoManager is null)
        {
            return;
        }

        var actionName = window.UndoManager.RedoActionName;
        var selectedIds = window.GetSelectedBrowserItems().Select(item => item.Id).ToHashSet(StringComparer.Ordinal);
        try
        {
            await window.UndoManager.RedoAsync();
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            window.UpdateUndoRedoState();
            window.StatusText = Localizer.Format(TextKeys.RedoFailed, PresentationExceptionText.Describe(exception));
            return;
        }

        window.SelectedBrowserItem = null;
        window.SelectedBrowserItems = new List<CatalogDocument>();

        window.UpdateUndoRedoState();
        window.RefreshTreeNodes();
        window.RefreshBrowserItemsForSelection();
        window.RestoreHistorySelection(selectedIds);

        window.IsDirtyDocument = window.UndoManager.IsDirty;
        window.NotifyLiveSourceFoldersChanged();
        window.ShowTransientStatus(Localizer.Format(TextKeys.RedoCompleted, actionName ?? string.Empty));
    }
}
