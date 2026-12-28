using SkyCD.SDK.UI.Toolbars;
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

namespace SkyCD.Presentation.UserInterfaceCommands.Edit;

[ToolbarCategory(AppUiKeys.ToolsMenu, 16)]
internal sealed class FindCatalogItemsCommand(ILocalizationService localizer, MainWindowViewModel catalogViewModel)
    : BuiltInMenuAndToolbarCommand(FindCatalogItemsCommand.Id, TextKeys.Find, "Edit", localizer,
        BuiltInToolbarArtwork.Find), IToggleableMenuItem, IToolbarButton
{
    internal const string Id = "skycd.find";

    public override string? Description => Localizer.Get("core.menu.commands.find");
    public override object? DisplayIcon => IsActivated ? '✓' : '\u00A0';
    public override string? InputGesture => "Ctrl+F";
    public bool IsActivated => catalogViewModel.IsQuickFilterOpen;
    public override string? Key => "edit_find";

    public override Task ExecuteAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        catalogViewModel.IsQuickFilterOpen = true;
        catalogViewModel.RequestFindCatalog();
        return Task.CompletedTask;
    }

    public override Task<bool> IsEnabledAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection) =>
        Task.FromResult(CanExecuteInMenu);

    Task IToolbarButton.ExecuteAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (catalogViewModel.IsQuickFilterOpen)
        {
            catalogViewModel.CloseQuickFilter();
            return Task.CompletedTask;
        }

        return ExecuteAsync(catalog, selection, cancellationToken);
    }
}
