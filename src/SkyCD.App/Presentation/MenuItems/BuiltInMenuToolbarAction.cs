using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.Database.Catalog.Items;
using SkyCD.Presentation.Toolbars;
using SkyCD.SDK.UI;
using SkyCD.SDK.UI.Toolbars;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.MenuItems;

internal abstract class BuiltInMenuToolbarAction(
    string commandId, string titleKey, string location, ILocalizationService localizer,
    string toolbarId, string toolbarCategoryKey, byte[] artwork, string? toolbarTitleKey = null)
    : BuiltInMenuItem(commandId, titleKey, location, localizer), IUserInterfaceCommand, IBuiltInToolbarButton
{
    protected virtual bool ToolbarChecked => false;
    protected virtual bool ToolbarToggle => false;

    bool IBuiltInToolbarButton.CanExecute => CanExecuteInMenu;
    string IBuiltInToolbarButton.Category => MnemonicText.Strip(Localizer.Get(toolbarCategoryKey));
    bool IBuiltInToolbarButton.IsChecked => ToolbarChecked;
    bool IBuiltInToolbarButton.IsToggle => ToolbarToggle;
    string IToolbarButton.CommandId => toolbarId;
    byte[] IToolbarButton.Icon => artwork;
    string IToolbarButton.Title => toolbarTitleKey is null ? Title : Localizer.Get(toolbarTitleKey);
    byte[] IUserInterfaceCommand.ToolbarIcon => artwork;

    Task IToolbarButton.ExecuteAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection,
        CancellationToken cancellationToken) => ExecuteFromToolbarAsync(catalog, selection, cancellationToken);

    protected virtual Task ExecuteFromToolbarAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection,
        CancellationToken cancellationToken) => ExecuteAsync(catalog, selection, cancellationToken);
}
