using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.Database.Catalog.Items;
using SkyCD.Presentation.Localization;
using SkyCD.Presentation.ViewModels;

namespace SkyCD.Presentation.MenuItems.Edit;

internal sealed class OpenFromOriginalLocationMenuAction(ICommand command, ActivePane pane)
    : BuiltInMenuItem("skycd.open-from-original-location", command, AppUiKeys.OpenFromOriginalLocation)
{
    public override string? Key => "open_from_original_location";
    public override object? Parameter => pane;

    public override Task<bool> IsEnabledAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection) =>
        Task.FromResult(Command.CanExecute(Parameter));

    public override Task ExecuteAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (Command.CanExecute(Parameter)) Command.Execute(Parameter);
        return Task.CompletedTask;
    }
}
