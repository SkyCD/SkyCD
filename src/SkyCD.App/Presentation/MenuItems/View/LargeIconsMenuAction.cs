using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.Database.Catalog.Items;
using SkyCD.Presentation.Localization;

namespace SkyCD.Presentation.MenuItems.View;

internal sealed class LargeIconsMenuAction(MainWindowViewModel window)
    : BuiltInMenuItem("skycd.large-icons", TextKeys.LargeIconsMenu)
{
    public override ICommand Command => window.SetViewModeCommand;
    public override string? Key => "view_large";
    public override object? Parameter => "LargeIcons";
    public override object? DisplayIcon => window.IsLargeIconsViewChecked ? '✓' : '\u00A0';

    public override Task<bool> IsEnabledAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection) =>
        Task.FromResult(window.SetViewModeCommand.CanExecute("LargeIcons"));

    public override Task ExecuteAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (window.SetViewModeCommand.CanExecute("LargeIcons"))
        {
            window.SetViewModeCommand.Execute("LargeIcons");
        }

        return Task.CompletedTask;
    }
}
