using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.Database.Catalog.Items;
using SkyCD.Presentation.Toolbars;
using SkyCD.SDK.UI.Toolbars;
using SkyCD.UI.Localization;
using SkyCD.Presentation.Menus.Items;

namespace SkyCD.Presentation.UserInterfaceCommands;

internal abstract class BuiltInMenuAndToolbarCommand(
    string commandId, string titleKey, string location, ILocalizationService localizer,
    string toolbarCategoryKey, byte[] artwork)
    : BuiltInMenuItem(commandId, titleKey, location, localizer), IBuiltInToolbarButton
{
    public override byte[] Icon => artwork;
    protected virtual bool ToolbarChecked => false;
    protected virtual bool ToolbarToggle => false;

    bool IBuiltInToolbarButton.CanExecute => CanExecuteInMenu;
    string IBuiltInToolbarButton.Category => MnemonicText.Strip(Localizer.Get(toolbarCategoryKey));
    bool IBuiltInToolbarButton.IsChecked => ToolbarChecked;
    bool IBuiltInToolbarButton.IsToggle => ToolbarToggle;

    Task IToolbarButton.ExecuteAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection,
        CancellationToken cancellationToken) => ExecuteFromToolbarAsync(catalog, selection, cancellationToken);

    protected virtual Task ExecuteFromToolbarAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection,
        CancellationToken cancellationToken) => ExecuteAsync(catalog, selection, cancellationToken);
}
