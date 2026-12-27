using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.Database.Catalog.Items;
using SkyCD.Presentation.Localization;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.MenuItems.View;

internal sealed class ConfigureDetailsColumnsMenuAction(MainWindowViewModel window)
    : BuiltInMenuItem("skycd.configure-details-columns", AppUiKeys.ConfigureColumns)
{
    public override string? Description => LocalizationService.Current.Get("core.menu.commands.column_options");
    internal static string LocalizedTitle => LocalizationService.Current.Get(AppUiKeys.ConfigureColumns);

    public override string? Key => "details_columns_options";

    public override Task<bool> IsEnabledAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection) =>
        Task.FromResult(CanExecuteInMenu);

    public override Task ExecuteAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        window.OpenDetailsColumnsOptions();
        return Task.CompletedTask;
    }
}
