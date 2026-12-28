using SkyCD.SDK.UI.Menu;
using SkyCD.Presentation.Toolbars;
using SkyCD.Presentation.Icons;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.Database.Catalog.Items;
using SkyCD.Presentation.Localization;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.UserInterfaceCommands.View;

[ToolbarCategory(AppUiKeys.ViewMenu, 14)]
internal sealed class ToggleStatusBarCommand(ILocalizationService localizer, MainWindowViewModel catalogViewModel)
    : BuiltInMenuAndToolbarCommand(ToggleStatusBarCommand.Id, TextKeys.StatusBar, "View", localizer,
        BuiltInToolbarArtwork.StatusBar), IToggleableMenuItem
{
    internal const string Id = "skycd.status-bar";

    public override string? Description => Localizer.Get("core.menu.commands.status_bar");
    public override object? DisplayIcon => IsActivated ? '✓' : '\u00A0';
    public bool IsActivated => catalogViewModel.IsStatusBarVisible;
    public override string? Key => "statusbar";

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
