using SkyCD.Presentation.Toolbars;
using SkyCD.Presentation.Icons;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.Database.Catalog.Items;
using SkyCD.Presentation.Localization;
using SkyCD.UI.Localization;
using SkyCD.Presentation.Menus;

namespace SkyCD.Presentation.UserInterfaceCommands.View;

[ToolbarCategory(AppUiKeys.ToolsMenu, 15)]
internal sealed class RefreshCatalogCommand(ILocalizationService localizer, MainWindowViewModel catalogViewModel)
    : BuiltInMenuAndToolbarCommand(RefreshCatalogCommand.Id, TextKeys.Refresh, "View", localizer,
        BuiltInToolbarArtwork.Refresh), IContextualMenuItem
{
    internal const string Id = "skycd.refresh";

    private object? activeRefreshProgress;
    private bool mainMenu;

    public override string? Description => Localizer.Get("core.menu.commands.refresh");
    public override string? InputGesture => mainMenu ? "F5" : null;

    public override Task ExecuteAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return RefreshCatalogAsync(cancellationToken);
    }

    public override Task<bool> IsEnabledAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection) =>
        Task.FromResult(CanExecuteInMenu);

    internal RefreshCatalogCommand InMainMenu()
    {
        mainMenu = true;
        return this;
    }

    internal async Task RefreshCatalogAsync(CancellationToken cancellationToken)
    {
        if (catalogViewModel.IsDisposed || !catalogViewModel.IsCatalogInteractionEnabled || catalogViewModel.IsProgressVisible)
        {
            return;
        }

        var folderId = catalogViewModel.SelectedTreeNode?.Key;
        catalogViewModel.IsCatalogRefreshing = true;
        try
        {
            catalogViewModel.StartOperation(Localizer.Get(TextKeys.UpdatingView));
            var sourceError = await RefreshViewedSourceAsync(folderId, cancellationToken);
            if (!catalogViewModel.IsDisposed)
            {
                ReloadCatalogViews(sourceError);
            }
        }
        finally
        {
            activeRefreshProgress = null;
            catalogViewModel.IsProgressVisible = false;
            catalogViewModel.ProgressValue = 0;
            catalogViewModel.IsCatalogRefreshing = false;
        }
    }

    private async Task<string?> RefreshViewedSourceAsync(string? folderId, CancellationToken cancellationToken)
    {
        if (catalogViewModel.CatalogSourceHost is not { } host || string.IsNullOrEmpty(folderId))
        {
            return null;
        }

        var execution = activeRefreshProgress = new object();
        var progress = new Progress<int>(value =>
        {
            if (catalogViewModel.IsCatalogRefreshing && ReferenceEquals(activeRefreshProgress, execution))
            {
                catalogViewModel.SetProgress(Math.Max(catalogViewModel.ProgressValue, Math.Clamp(value, 0, 85)));
            }
        });
        try
        {
            await host.RefreshViewedSourceAsync(folderId, progress, cancellationToken);
            return null;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return null;
        }
        catch (Exception exception)
        {
            return PresentationExceptionText.Describe(exception);
        }
    }

    private void ReloadCatalogViews(string? sourceError)
    {
        catalogViewModel.SetProgress(Math.Max(catalogViewModel.ProgressValue, 60), Localizer.Get(TextKeys.ParsingCatalog));
        catalogViewModel.RefreshTreeNodes();
        catalogViewModel.RefreshBrowserItemsForSelection();
        catalogViewModel.InvalidatePreviewImageCache();
        catalogViewModel.CompleteOperation();

        if (sourceError is not null)
        {
            catalogViewModel.SetStatus(sourceError);
        }
    }
}
