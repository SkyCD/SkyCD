using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.Database.Catalog.Items;
using SkyCD.Presentation.Localization;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.MenuItems.View;

internal sealed class ConfigureDetailsColumnsMenuAction(MainWindowViewModel window)
    : BuiltInMenuItem("skycd.configure-details-columns", AppUiKeys.ConfigureColumns)
{
    public override ICommand Command => window.OpenDetailsColumnsOptionsCommand;
    internal static string LocalizedTitle => LocalizationService.Current.Get(AppUiKeys.ConfigureColumns);

    public override string? Key => "details_columns_options";

    public override Task<bool> IsEnabledAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection) =>
        Task.FromResult(window.OpenDetailsColumnsOptionsCommand.CanExecute(null));

    public override Task ExecuteAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (window.OpenDetailsColumnsOptionsCommand.CanExecute(null))
        {
            window.OpenDetailsColumnsOptionsCommand.Execute(null);
        }

        return Task.CompletedTask;
    }
}
