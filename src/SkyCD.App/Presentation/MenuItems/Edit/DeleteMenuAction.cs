using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using SkyCD.Presentation.Localization;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.Database.Catalog.Items;
using SkyCD.SDK.UI.Menu;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.MenuItems.Edit;

internal sealed class DeleteMenuAction : IBuiltInMenuItem, IPositionedMenuItem, IMenuPluginCapability
{
    private readonly IAsyncRelayCommand command;

    private DeleteMenuAction(IAsyncRelayCommand command, string commandId, string location, string? parameter)
    {
        this.command = command;
        CommandId = commandId;
        Location = location;
        Parameter = parameter;
    }

    internal static IReadOnlyCollection<IMenuPluginCapability> Create(IAsyncRelayCommand command) =>
    [
        new DeleteMenuAction(command, "skycd.delete.edit", IBuiltInMenuItem.Edit, null),
        new DeleteMenuAction(command, "skycd.delete.browser", IBuiltInMenuItem.Browser, "list"),
        new DeleteMenuAction(command, "skycd.delete.tree", IBuiltInMenuItem.Tree, "tree")
    ];

    public IReadOnlyCollection<IPositionedMenuItem> MenuContributions => Location == IBuiltInMenuItem.Edit ? [this] : [];
    public IReadOnlyCollection<IPositionedMenuItem> ContextMenuContributions => Location == IBuiltInMenuItem.Edit ? [] : [this];

    public string CommandId { get; }
    public string Location { get; }
    public string Title => LocalizationService.Current.Get(TextKeys.Delete);
    public int Order => 20;
    public byte[] Icon => [];
    public ICommand Command => command;
    public object? Parameter { get; }
    public string InputGesture => "Delete";

    public Task<bool> IsEnabledAsync(ICatalog catalog) => Task.FromResult(command.CanExecute(Parameter));

    public Task<bool> IsEnabledAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection) =>
        IsEnabledAsync(catalog);

    public Task ExecuteAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection,
        CancellationToken cancellationToken) => ExecuteAsync(catalog, cancellationToken);

    public Task ExecuteAsync(ICatalog catalog, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return command.CanExecute(Parameter) ? command.ExecuteAsync(Parameter) : Task.CompletedTask;
    }
}
