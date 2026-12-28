using SkyCD.Presentation.Icons;
using SkyCD.Presentation.Toolbars;
using SkyCD.SDK.UI;
using SkyCD.SDK.UI.Toolbars;
using System;
using System.Linq;
using SkyCD.Documents;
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

internal sealed class DeleteMenuAction(ILocalizationService localizer, MainWindowViewModel catalogViewModel) : IContextualMenuItem, IUserInterfaceCommand, IBuiltInToolbarButton, IMenuPluginCapability
{
    internal enum Placement
    {
        Edit,
        Browser,
        Tree
    }

    private Placement placement;

    public bool CanExecuteInMenu => catalogViewModel.CanDeleteItem(Parameter);
    public string CommandId => placement switch
    {
        Placement.Browser => "skycd.delete.browser",
        Placement.Tree => "skycd.delete.tree",
        _ => "skycd.delete.edit"
    };
    public IReadOnlyCollection<IPositionedMenuItem> ContextMenuContributions => placement == Placement.Edit ? [] : [this];
    public string? Description => localizer.Get("core.menu.commands.delete_item");
    public string InputGesture => "Delete";
    public string Location => placement switch
    {
        Placement.Browser => IBuiltInMenuItem.Browser,
        Placement.Tree => IBuiltInMenuItem.Tree,
        _ => IBuiltInMenuItem.Edit
    };
    public IReadOnlyCollection<IPositionedMenuItem> MenuContributions => placement == Placement.Edit ? [this] : [];
    public int Order => 20;
    public object? Parameter => placement switch
    {
        Placement.Browser => "list",
        Placement.Tree => "tree",
        _ => null
    };
    public string Title => localizer.Get(TextKeys.Delete);

    bool IBuiltInToolbarButton.CanExecute => CanExecuteInMenu;
    string IBuiltInToolbarButton.Category => MnemonicText.Strip(localizer.Get(AppUiKeys.EditMenu));
    string IToolbarButton.CommandId => ToolbarCommandIds.DeleteItem;
    byte[] IMenuItem.Icon => [];
    byte[] IToolbarButton.Icon => BuiltInToolbarArtwork.DeleteItem;
    byte[] IUserInterfaceCommand.ToolbarIcon => BuiltInToolbarArtwork.DeleteItem;

    public Task ExecuteAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection,
        CancellationToken cancellationToken) => ExecuteAsync(catalog, cancellationToken);

    public Task ExecuteAsync(ICatalog catalog, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return CanExecuteInMenu
            ? DeleteSelectionAsync(Parameter)
            : Task.CompletedTask;
    }

    public Task<bool> IsEnabledAsync(ICatalog catalog) => Task.FromResult(CanExecuteInMenu);

    public Task<bool> IsEnabledAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection) =>
        IsEnabledAsync(catalog);

    internal DeleteMenuAction AtPlacement(Placement targetPlacement)
    {
        placement = targetPlacement;
        return this;
    }

    internal static IReadOnlyCollection<IMenuPluginCapability> Create(MainWindowViewModel catalogViewModel) =>
    [
        catalogViewModel.ResolveMenuAction<DeleteMenuAction>().AtPlacement(Placement.Edit),
        catalogViewModel.ResolveMenuAction<DeleteMenuAction>().AtPlacement(Placement.Browser),
        catalogViewModel.ResolveMenuAction<DeleteMenuAction>().AtPlacement(Placement.Tree)
    ];

    internal async Task DeleteSelectionAsync(object? parameter)
    {
        var targetPane = catalogViewModel.ResolveTargetPane(parameter);
        var browserItems = targetPane == ActivePane.Browser ? catalogViewModel.GetSelectedBrowserItems() : [];
        // No ConfigureAwait(false): the deletion below touches UI-bound state and must resume on the caller's context.
        if (catalogViewModel.DeleteConfirmation is { } confirm && !await ConfirmDeleteAsync(confirm, targetPane, browserItems))
        {
            return;
        }

        try
        {
            if (targetPane == ActivePane.Tree)
            {
                await catalogViewModel.DeleteSelectedTreeNodeAsync();
            }
            else
            {
                await catalogViewModel.DeleteSelectedBrowserItemsAsync(browserItems);
            }
        }
        catch (Exception exception)
        {
            catalogViewModel.EndDeleteProgress();
            catalogViewModel.StatusText = localizer.Format(TextKeys.DeleteFailed,
                PresentationExceptionText.Describe(exception.GetBaseException()));
        }
    }

    private async Task<bool> ConfirmDeleteAsync(Func<string, string, Task<bool>> confirm, ActivePane targetPane,
        IReadOnlyList<CatalogDocument> browserItems)
    {
        string question;
        if (targetPane == ActivePane.Tree)
        {
            if (catalogViewModel.SelectedTreeNode is not { } node || !catalogViewModel.CanDeleteTreeNode(node))
            {
                return true;
            }

            question = localizer.Format(TextKeys.DeleteItemConfirm, node.Title);
        }
        else
        {
            if (browserItems.Count == 0)
            {
                return true;
            }

            question = browserItems.Count == 1
                ? localizer.Format(TextKeys.DeleteItemConfirm, browserItems[0].Name)
                : localizer.Format(TextKeys.DeleteItemsConfirm, browserItems.Count,
                    string.Join(", ", browserItems.Take(3).Select(item => item.Name)));
        }

        return await confirm(localizer.Get(TextKeys.DeleteItemsTitle), question)
            .ConfigureAwait(false);
    }
}
