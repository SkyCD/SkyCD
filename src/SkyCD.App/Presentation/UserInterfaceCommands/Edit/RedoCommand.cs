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

[ToolbarCategory(AppUiKeys.EditMenu, 5)]
internal sealed class RedoCommand(ILocalizationService localizer, MainWindowViewModel catalogViewModel)
    : BuiltInMenuAndToolbarCommand(RedoCommand.Id, TextKeys.Redo, "Edit", localizer,
        BuiltInToolbarArtwork.Redo)
{
    internal const string Id = "skycd.redo";

    public override bool CanExecuteInMenu => catalogViewModel.CanRedo;
    public override string? Description => Localizer.Get("core.menu.commands.redo");
    public override string? InputGesture => OperatingSystem.IsMacOS() ? "Meta+Shift+Z" : "Ctrl+Y";

    public override Task ExecuteAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!CanExecuteInMenu) return Task.CompletedTask;

        return RedoLastEditAsync();
    }

    public override Task<bool> IsEnabledAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection) =>
        Task.FromResult(CanExecuteInMenu);

    internal async Task RedoLastEditAsync()
    {
        if (catalogViewModel.UndoManager is null)
        {
            return;
        }

        var actionName = catalogViewModel.UndoManager.RedoActionName;
        var selectedIds = catalogViewModel.GetSelectedBrowserItems().Select(item => item.Id).ToHashSet(StringComparer.Ordinal);
        try
        {
            await catalogViewModel.UndoManager.RedoAsync();
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            catalogViewModel.UpdateUndoRedoState();
            catalogViewModel.StatusText = Localizer.Format(TextKeys.RedoFailed, PresentationExceptionText.Describe(exception));
            return;
        }

        catalogViewModel.SelectedBrowserItem = null;
        catalogViewModel.SelectedBrowserItems = new List<CatalogDocument>();

        catalogViewModel.UpdateUndoRedoState();
        catalogViewModel.RefreshTreeNodes();
        catalogViewModel.RefreshBrowserItemsForSelection();
        catalogViewModel.RestoreHistorySelection(selectedIds);

        catalogViewModel.IsDirtyDocument = catalogViewModel.UndoManager.IsDirty;
        catalogViewModel.NotifyLiveSourceFoldersChanged();
        catalogViewModel.ShowTransientStatus(Localizer.Format(TextKeys.RedoCompleted, actionName ?? string.Empty));
    }
}
