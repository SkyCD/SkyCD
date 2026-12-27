using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.Database.Catalog.Items;
using SkyCD.Presentation.Localization;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.MenuItems.Edit;

internal sealed class AddMenuAction(MainWindowViewModel window)
    : BuiltInMenuItem("skycd.add", TextKeys.Add)
{
    public override string? Description => LocalizationService.Current.Get("core.menu.commands.add_item");
    public override string? InputGesture => "F2";

    public override Task<bool> IsEnabledAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection) =>
        Task.FromResult(CanExecuteInMenu);

    public override Task ExecuteAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        window.AddItem();
        return Task.CompletedTask;
    }
}
