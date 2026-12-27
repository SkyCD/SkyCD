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
    : BuiltInMenuItem("skycd.status-bar", TextKeys.StatusBar, localizer)
{
    public override string? Description => Localizer.Get("core.menu.commands.status_bar");
    public override string? Key => "statusbar";
    public override object? DisplayIcon => catalogViewModel.IsStatusBarVisible ? '✓' : '\u00A0';

    public override Task<bool> IsEnabledAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection) =>
        Task.FromResult(CanExecuteInMenu);

    public override Task ExecuteAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ToggleStatusBar();
        return Task.CompletedTask;
    }
    internal void ToggleStatusBar()
    {
        catalogViewModel.IsStatusBarVisible = !catalogViewModel.IsStatusBarVisible;
    }
}
