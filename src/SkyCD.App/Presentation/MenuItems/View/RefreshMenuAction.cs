using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.Database.Catalog.Items;
using SkyCD.Presentation.Localization;

namespace SkyCD.Presentation.MenuItems.View;

internal sealed class RefreshMenuAction(IAsyncRelayCommand command, bool mainMenu)
    : BuiltInMenuItem("skycd.refresh", command, TextKeys.Refresh)
{
    public override string? InputGesture => mainMenu ? "F5" : null;

    public override Task<bool> IsEnabledAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection) =>
        Task.FromResult(Enabled && Command.CanExecute(Parameter));

    public override Task ExecuteAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Enabled && command.CanExecute(Parameter) ? command.ExecuteAsync(Parameter) : Task.CompletedTask;
    }
}
