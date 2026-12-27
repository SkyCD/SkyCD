using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.Database.Catalog.Items;
using SkyCD.Presentation.Localization;

namespace SkyCD.Presentation.MenuItems.View;

internal sealed class StatusBarMenuAction(MainWindowViewModel window)
    : BuiltInMenuItem("skycd.status-bar", TextKeys.StatusBar)
{
    public override ICommand Command => window.ToggleStatusBarCommand;
    public override string? Key => "statusbar";
    public override object? DisplayIcon => window.IsStatusBarVisible ? '✓' : '\u00A0';

    public override Task<bool> IsEnabledAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection) =>
        Task.FromResult(window.ToggleStatusBarCommand.CanExecute(null));

    public override Task ExecuteAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (window.ToggleStatusBarCommand.CanExecute(null))
        {
            window.ToggleStatusBarCommand.Execute(null);
        }

        return Task.CompletedTask;
    }
}
