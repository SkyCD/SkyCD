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

[ToolbarCategory(AppUiKeys.ViewMenu, 11)]
internal sealed class ShowLargeIconsCommand(ILocalizationService localizer, MainWindowViewModel catalogViewModel)
    : BuiltInMenuAndToolbarCommand(ShowLargeIconsCommand.Id, TextKeys.LargeIconsMenu, "View", localizer,
        BuiltInToolbarArtwork.ViewLargeIcons), IToggleableMenuItem
{
    internal const string Id = "skycd.large-icons";

    public override string? Description => Localizer.Format("core.menu.commands.view_mode", MnemonicText.Strip(Title));
    public override object? DisplayIcon => IsActivated ? '✓' : '\u00A0';
    public bool IsActivated => catalogViewModel.IsLargeIconsViewChecked;
    public override string? Key => "view_large";
    public override object? Parameter => "LargeIcons";

    public override Task ExecuteAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ViewModeSelection.Apply(catalogViewModel, BrowserViewMode.LargeIcons, Localizer);
        return Task.CompletedTask;
    }

    public override Task<bool> IsEnabledAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection) =>
        Task.FromResult(CanExecuteInMenu);
}
