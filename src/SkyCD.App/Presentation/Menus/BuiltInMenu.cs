using System.Collections.Generic;
using SkyCD.Presentation.UserInterfaceCommands.Edit;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.UI.Menu;

namespace SkyCD.Presentation.Menus;

internal sealed class BuiltInMenu(MainWindowViewModel catalogViewModel) : IMenuPluginCapability
{
    public IReadOnlyCollection<IPositionedMenuItem> ContextMenuContributions { get; } =
    [
        catalogViewModel.ResolveMenuAction<RenameCatalogItemCommand>().ForPane(ActivePane.Browser),
        catalogViewModel.ResolveMenuAction<RenameCatalogItemCommand>().ForPane(ActivePane.Tree),
        catalogViewModel.ResolveMenuAction<DeleteCatalogItemsCommand>().AtPlacement(DeleteCatalogItemsCommand.Placement.Browser),
        catalogViewModel.ResolveMenuAction<DeleteCatalogItemsCommand>().AtPlacement(DeleteCatalogItemsCommand.Placement.Tree)
    ];

    public IReadOnlyCollection<IPositionedMenuItem> MenuContributions { get; } =
    [
        catalogViewModel.ResolveMenuAction<DeleteCatalogItemsCommand>().AtPlacement(DeleteCatalogItemsCommand.Placement.Edit)
    ];
}
