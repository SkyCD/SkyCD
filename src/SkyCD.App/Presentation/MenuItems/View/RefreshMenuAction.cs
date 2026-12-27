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

internal sealed class RefreshMenuAction(ILocalizationService localizer, MainWindowViewModel window, bool mainMenu)
    : BuiltInMenuItem("skycd.refresh", TextKeys.Refresh, localizer)
{
    private object? activeRefreshProgress;

    public override string? Description => Localizer.Get("core.menu.commands.refresh");
    public override string? InputGesture => mainMenu ? "F5" : null;

    public override Task<bool> IsEnabledAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection) =>
        Task.FromResult(CanExecuteInMenu);

    public override Task ExecuteAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return RunAsync(cancellationToken);
    }
    internal async Task RunAsync(CancellationToken cancellationToken)
    {
        if (window.IsDisposed || !window.IsCatalogInteractionEnabled || window.IsProgressVisible)
        {
            return;
        }

        var folderId = window.SelectedTreeNode?.Key;
        window.IsCatalogRefreshing = true;
        try
        {
            window.StartOperation(Localizer.Get(TextKeys.UpdatingView));
            string? sourceError = null;
            if (window.CatalogSourceHost is { } host && !string.IsNullOrEmpty(folderId))
            {
                var execution = activeRefreshProgress = new object();
                var progress = new Progress<int>(value =>
                {
                    if (window.IsCatalogRefreshing && ReferenceEquals(activeRefreshProgress, execution))
                    {
                        window.SetProgress(Math.Max(window.ProgressValue, Math.Clamp(value, 0, 85)));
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

            if (window.IsDisposed)
            {
                return;
            }

            window.SetProgress(Math.Max(window.ProgressValue, 60), Localizer.Get(TextKeys.ParsingCatalog));
            window.RefreshTreeNodes();
            window.RefreshBrowserItemsForSelection();
            window.InvalidatePreviewImageCache();

            window.CompleteOperation();
            if (sourceError is not null)
            {
                window.SetStatus(sourceError);
            }
        }
        finally
        {
            activeRefreshProgress = null;
            window.IsProgressVisible = false;
            window.ProgressValue = 0;
            window.IsCatalogRefreshing = false;
        }
    }
}
