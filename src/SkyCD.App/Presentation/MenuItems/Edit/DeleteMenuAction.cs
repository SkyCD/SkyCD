using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using SkyCD.Presentation.Localization;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.Database.Catalog.Items;
using SkyCD.SDK.UI.Menu;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.MenuItems.Edit;

internal sealed class DeleteMenuAction : IBuiltInMenuItem, IPositionedMenuItem, IMenuPluginCapability
{
    private readonly MainWindowViewModel window;

    private DeleteMenuAction(MainWindowViewModel window, string commandId, string location, string? parameter)
    {
        this.window = window;
        CommandId = commandId;
        Location = location;
        Parameter = parameter;
    }

    internal static IReadOnlyCollection<IMenuPluginCapability> Create(MainWindowViewModel window) =>
    [
        new DeleteMenuAction(window, "skycd.delete.edit", IBuiltInMenuItem.Edit, null),
        new DeleteMenuAction(window, "skycd.delete.browser", IBuiltInMenuItem.Browser, "list"),
        new DeleteMenuAction(window, "skycd.delete.tree", IBuiltInMenuItem.Tree, "tree")
    ];

    public IReadOnlyCollection<IPositionedMenuItem> MenuContributions => Location == IBuiltInMenuItem.Edit ? [this] : [];
    public IReadOnlyCollection<IPositionedMenuItem> ContextMenuContributions => Location == IBuiltInMenuItem.Edit ? [] : [this];

    public string CommandId { get; }
    public string Location { get; }
    public string Title => LocalizationService.Current.Get(TextKeys.Delete);
    public int Order => 20;
    public byte[] Icon => [];
    public ICommand Command => window.DeleteItemCommand;
    public object? Parameter { get; }
    public string InputGesture => "Delete";

    public Task<bool> IsEnabledAsync(ICatalog catalog) => Task.FromResult(window.DeleteItemCommand.CanExecute(Parameter));

    public Task<bool> IsEnabledAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection) =>
        IsEnabledAsync(catalog);

    public Task ExecuteAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection,
        CancellationToken cancellationToken) => ExecuteAsync(catalog, cancellationToken);

    public Task ExecuteAsync(ICatalog catalog, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return window.DeleteItemCommand.CanExecute(Parameter)
            ? window.DeleteItemCommand.ExecuteAsync(Parameter)
            : Task.CompletedTask;
    }
}
