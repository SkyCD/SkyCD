using SkyCD.Presentation.Icons;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.Database.Catalog.Items;
using SkyCD.Presentation.Localization;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.MenuItems.View;

internal sealed class StatusBarMenuAction(ILocalizationService localizer, MainWindowViewModel catalogViewModel)
    : BuiltInMenuToolbarAction("skycd.status-bar", TextKeys.StatusBar, "View", localizer,
        ToolbarCommandIds.StatusBar, AppUiKeys.ViewMenu, BuiltInToolbarArtwork.StatusBar)
{
    public override string? Description => Localizer.Get("core.menu.commands.status_bar");
    public override object? DisplayIcon => catalogViewModel.IsStatusBarVisible ? '✓' : '\u00A0';
    public override string? Key => "statusbar";

    protected override bool ToolbarChecked => catalogViewModel.IsStatusBarVisible;
    protected override bool ToolbarToggle => true;

    public override Task ExecuteAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        catalogViewModel.IsStatusBarVisible = !catalogViewModel.IsStatusBarVisible;
        return Task.CompletedTask;
    }

    public override Task<bool> IsEnabledAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection) =>
        Task.FromResult(CanExecuteInMenu);
}
