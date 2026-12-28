using SkyCD.Presentation.UserInterfaceCommands.Tools;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.Database.Catalog.Items;
using SkyCD.Presentation.Localization;
using SkyCD.UI.Localization;
using SkyCD.Presentation.Menus.Items;

namespace SkyCD.Presentation.UserInterfaceCommands.View;

internal sealed class ConfigureDetailsColumnsCommand(ILocalizationService localizer, MainWindowViewModel catalogViewModel)
    : BuiltInMenuItem("skycd.configure-details-columns", AppUiKeys.ConfigureColumns, "skycd.details-header", localizer)
{
    public override string? Description => Localizer.Get("core.menu.commands.column_options");
    public override string? Key => "details_columns_options";

    public override Task ExecuteAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        catalogViewModel.ResolveMenuAction<OpenOptionsCommand>().ShowOptions(OptionsDialogViewModel.DetailsColumnsCategoryId);
        return Task.CompletedTask;
    }

    public override Task<bool> IsEnabledAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection) =>
        Task.FromResult(CanExecuteInMenu);
}
