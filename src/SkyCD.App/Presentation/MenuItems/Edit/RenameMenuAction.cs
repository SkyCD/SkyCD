using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Presentation.Localization;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.Database.Catalog.Items;
using SkyCD.SDK.UI.Menu;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.MenuItems.Edit;

internal sealed class RenameMenuAction(ILocalizationService localizer, MainWindowViewModel catalogViewModel)
    : IContextualMenuItem, IPositionedMenuItem, IMenuPluginCapability
{
    private ActivePane pane;

    internal RenameMenuAction ForPane(ActivePane targetPane)
    {
        pane = targetPane;
        return this;
    }

    internal static IReadOnlyCollection<IMenuPluginCapability> Create(MainWindowViewModel catalogViewModel) =>
    [
        catalogViewModel.ResolveMenuAction<RenameMenuAction>().ForPane(ActivePane.Browser),
        catalogViewModel.ResolveMenuAction<RenameMenuAction>().ForPane(ActivePane.Tree)
    ];

    public IReadOnlyCollection<IPositionedMenuItem> MenuContributions => [];
    public IReadOnlyCollection<IPositionedMenuItem> ContextMenuContributions => [this];

    public string CommandId => pane == ActivePane.Tree ? "skycd.rename.tree" : "skycd.rename.browser";
    public string Location => pane == ActivePane.Tree ? IBuiltInMenuItem.Tree : IBuiltInMenuItem.Browser;
    public string Title => localizer.Get(TextKeys.Rename);
    public int Order => 10;
    public byte[] Icon => [];
    public bool CanExecuteInMenu => CanRename(catalogViewModel, pane);
    public string? Description => localizer.Get("core.menu.commands.rename");
    public object Parameter => pane == ActivePane.Tree ? "tree" : "list";
    public string? InputGesture => null;

    public Task<bool> IsEnabledAsync(ICatalog catalog) => Task.FromResult(CanExecuteInMenu);

    public Task<bool> IsEnabledAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection) =>
        IsEnabledAsync(catalog);

    public Task ExecuteAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection,
        CancellationToken cancellationToken) => ExecuteAsync(catalog, cancellationToken);

    public Task ExecuteAsync(ICatalog catalog, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        BeginRename();
        return Task.CompletedTask;
    }

    internal static bool CanRename(MainWindowViewModel catalogViewModel, ActivePane pane) =>
        pane == ActivePane.Tree
            ? catalogViewModel.CanRenameTreeNode(catalogViewModel.SelectedTreeNode)
            : catalogViewModel.CanRenameBrowserItem(catalogViewModel.SelectedBrowserItem);

    internal void BeginRename()
    {
        if (CanExecuteInMenu)
        {
            if (pane == ActivePane.Tree)
            {
                catalogViewModel.BeginRename(catalogViewModel.SelectedTreeNode!);
            }
            else
            {
                catalogViewModel.BeginBrowserItemRename(catalogViewModel.SelectedBrowserItem!);
            }
        }

    }
}
