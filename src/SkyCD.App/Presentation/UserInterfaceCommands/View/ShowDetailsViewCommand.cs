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
using SkyCD.UI.Controls.Lists;
using SkyCD.Presentation.Menus.View;

namespace SkyCD.Presentation.UserInterfaceCommands.View;

[ToolbarCategory(AppUiKeys.ViewMenu, 13)]
internal sealed class ShowDetailsViewCommand(ILocalizationService localizer, MainWindowViewModel catalogViewModel)
    : BuiltInMenuAndToolbarCommand(ShowDetailsViewCommand.Id, TextKeys.Details, "View", localizer,
        BuiltInToolbarArtwork.ViewDetails), IToggleableMenuItem
{
    internal const string Id = "skycd.details-view";

    public override string? Description => Localizer.Format("core.menu.commands.view_mode", MnemonicText.Strip(Title));
    public override object? DisplayIcon => IsActivated ? '✓' : '\u00A0';
    public bool IsActivated => catalogViewModel.IsDetailsViewChecked;
    public override string? Key => "view_details";
    public override object? Parameter => "Details";

    public override Task ExecuteAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ViewModeSelection.Apply(catalogViewModel, BrowserViewMode.Details, Localizer);
        return Task.CompletedTask;
    }

    public override Task<bool> IsEnabledAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection) =>
        Task.FromResult(CanExecuteInMenu);
}
