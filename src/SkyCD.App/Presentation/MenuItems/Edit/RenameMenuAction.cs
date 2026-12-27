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

internal sealed class RenameMenuAction : IBuiltInMenuItem, IPositionedMenuItem, IMenuPluginCapability
{
    private readonly MainWindowViewModel window;

    private RenameMenuAction(MainWindowViewModel window, string commandId, string location, string parameter)
    {
        this.window = window;
        CommandId = commandId;
        Location = location;
        Parameter = parameter;
    }

    internal static IReadOnlyCollection<IMenuPluginCapability> Create(MainWindowViewModel window) =>
    [
        new RenameMenuAction(window, "skycd.rename.browser", IBuiltInMenuItem.Browser, "list"),
        new RenameMenuAction(window, "skycd.rename.tree", IBuiltInMenuItem.Tree, "tree")
    ];

    public IReadOnlyCollection<IPositionedMenuItem> MenuContributions => [];
    public IReadOnlyCollection<IPositionedMenuItem> ContextMenuContributions => [this];

    public string CommandId { get; }
    public string Location { get; }
    public string Title => LocalizationService.Current.Get(TextKeys.Rename);
    public int Order => 10;
    public byte[] Icon => [];
    public bool CanExecuteInMenu => window.CanRenameItem(Parameter);
    public string? Description => LocalizationService.Current.Get("core.menu.commands.rename");
    public object Parameter { get; }
    public string? InputGesture => null;

    public Task<bool> IsEnabledAsync(ICatalog catalog) => Task.FromResult(CanExecuteInMenu);

    public Task<bool> IsEnabledAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection) =>
        IsEnabledAsync(catalog);

    public Task ExecuteAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection,
        CancellationToken cancellationToken) => ExecuteAsync(catalog, cancellationToken);

    public Task ExecuteAsync(ICatalog catalog, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (CanExecuteInMenu)
        {
            window.RenameItem(Parameter);
        }

        return Task.CompletedTask;
    }
}
