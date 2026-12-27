using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.Database.Catalog.Items;
using SkyCD.Presentation.Localization;

namespace SkyCD.Presentation.MenuItems.View;

internal sealed class DetailsViewMenuAction(MainWindowViewModel window)
    : BuiltInMenuItem("skycd.details-view", TextKeys.Details)
{
    public override ICommand Command => window.SetViewModeCommand;
    public override string? Key => "view_details";
    public override object? Parameter => "Details";
    public override object? DisplayIcon => window.IsDetailsViewChecked ? '✓' : '\u00A0';

    public override Task<bool> IsEnabledAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection) =>
        Task.FromResult(window.SetViewModeCommand.CanExecute("Details"));

    public override Task ExecuteAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (window.SetViewModeCommand.CanExecute("Details"))
        {
            window.SetViewModeCommand.Execute("Details");
        }

        return Task.CompletedTask;
    }
}
