using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.Database.Catalog.Items;
using SkyCD.Presentation.Localization;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.MenuItems.View;

internal sealed class RefreshMenuAction(ILocalizationService localizer, MainWindowViewModel catalogViewModel)
    : BuiltInMenuItem("skycd.refresh", TextKeys.Refresh, localizer), IContextualMenuItem
{
    private bool mainMenu;

    internal RefreshMenuAction InMainMenu()
    {
        mainMenu = true;
        return this;
    }

    private object? activeRefreshProgress;

    public override string? Description => Localizer.Get("core.menu.commands.refresh");
    public override string? InputGesture => mainMenu ? "F5" : null;

    public override Task<bool> IsEnabledAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection) =>
        Task.FromResult(CanExecuteInMenu);

    public override Task ExecuteAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return RefreshCatalogAsync(cancellationToken);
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
            string? sourceError = null;
            if (catalogViewModel.CatalogSourceHost is { } host && !string.IsNullOrEmpty(folderId))
            {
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
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                }
                catch (Exception exception)
                {
                    sourceError = PresentationExceptionText.Describe(exception);
                }
            }

            if (catalogViewModel.IsDisposed)
            {
                return;
            }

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
        finally
        {
            activeRefreshProgress = null;
            catalogViewModel.IsProgressVisible = false;
            catalogViewModel.ProgressValue = 0;
            catalogViewModel.IsCatalogRefreshing = false;
        }
    }
}
