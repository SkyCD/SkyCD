using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.Database.Catalog.Items;
using SkyCD.Presentation.Localization;

namespace SkyCD.Presentation.MenuItems.View;

internal sealed class SmallIconsMenuAction(MainWindowViewModel window)
    : BuiltInMenuItem("skycd.small-icons", TextKeys.SmallIcons2)
{
    public override ICommand Command => window.SetViewModeCommand;
    public override string? Key => "view_small";
    public override object? Parameter => "SmallIcons";
    public override object? DisplayIcon => window.IsSmallIconsViewChecked ? '✓' : '\u00A0';

    public override Task<bool> IsEnabledAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection) =>
        Task.FromResult(window.SetViewModeCommand.CanExecute("SmallIcons"));

    public override Task ExecuteAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (window.SetViewModeCommand.CanExecute("SmallIcons"))
        {
            window.SetViewModeCommand.Execute("SmallIcons");
        }

        return Task.CompletedTask;
    }
}
