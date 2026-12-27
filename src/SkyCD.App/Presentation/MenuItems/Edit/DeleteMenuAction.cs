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

internal sealed class DeleteMenuAction(ILocalizationService localizer, MainWindowViewModel window,
    DeleteMenuAction.Placement placement) : IBuiltInMenuItem, IPositionedMenuItem, IMenuPluginCapability
{
    internal enum Placement
    {
        Edit,
        Browser,
        Tree
    }

    internal static IReadOnlyCollection<IMenuPluginCapability> Create(MainWindowViewModel window) =>
    [
        window.CreateMenuAction<DeleteMenuAction>(Placement.Edit),
        window.CreateMenuAction<DeleteMenuAction>(Placement.Browser),
        window.CreateMenuAction<DeleteMenuAction>(Placement.Tree)
    ];

    public IReadOnlyCollection<IPositionedMenuItem> MenuContributions => placement == Placement.Edit ? [this] : [];
    public IReadOnlyCollection<IPositionedMenuItem> ContextMenuContributions => placement == Placement.Edit ? [] : [this];

    public string CommandId => placement switch
    {
        Placement.Browser => "skycd.delete.browser",
        Placement.Tree => "skycd.delete.tree",
        _ => "skycd.delete.edit"
    };
    public string Location => placement switch
    {
        Placement.Browser => IBuiltInMenuItem.Browser,
        Placement.Tree => IBuiltInMenuItem.Tree,
        _ => IBuiltInMenuItem.Edit
    };
    public string Title => localizer.Get(TextKeys.Delete);
    public int Order => 20;
    public byte[] Icon => [];
    public bool CanExecuteInMenu => window.CanDeleteItem(Parameter);
    public string? Description => localizer.Get("core.menu.commands.delete_item");
    public object? Parameter => placement switch
    {
        Placement.Browser => "list",
        Placement.Tree => "tree",
        _ => null
    };
    public string InputGesture => "Delete";

    public Task<bool> IsEnabledAsync(ICatalog catalog) => Task.FromResult(CanExecuteInMenu);

    public Task<bool> IsEnabledAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection) =>
        IsEnabledAsync(catalog);

    public Task ExecuteAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection,
        CancellationToken cancellationToken) => ExecuteAsync(catalog, cancellationToken);

    public Task ExecuteAsync(ICatalog catalog, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return CanExecuteInMenu
            ? window.DeleteItemAsync(Parameter)
            : Task.CompletedTask;
    }
}
