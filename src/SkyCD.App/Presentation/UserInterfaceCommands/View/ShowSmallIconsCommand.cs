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

[ToolbarCategory(AppUiKeys.ViewMenu, 10)]
internal sealed class ShowSmallIconsCommand(ILocalizationService localizer, MainWindowViewModel catalogViewModel)
    : BuiltInMenuAndToolbarCommand(ShowSmallIconsCommand.Id, TextKeys.SmallIcons2, "View", localizer,
        BuiltInToolbarArtwork.ViewSmallIcons), IToggleableMenuItem
{
    internal const string Id = "skycd.small-icons";

    public override string? Description => Localizer.Format("core.menu.commands.view_mode", MnemonicText.Strip(Title));
    public override object? DisplayIcon => IsActivated ? '✓' : '\u00A0';
    public bool IsActivated => catalogViewModel.IsSmallIconsViewChecked;
    public override string? Key => "view_small";
    public override object? Parameter => "SmallIcons";

    public override Task ExecuteAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ViewModeSelection.Apply(catalogViewModel, BrowserViewMode.SmallIcons, Localizer);
        return Task.CompletedTask;
    }

    public override Task<bool> IsEnabledAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection) =>
        Task.FromResult(CanExecuteInMenu);
}
