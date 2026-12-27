using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.Database.Catalog.Items;
using SkyCD.Presentation.Localization;

namespace SkyCD.Presentation.MenuItems.Tools;

internal sealed class OptionsMenuAction(MainWindowViewModel window)
    : BuiltInMenuItem("skycd.options", TextKeys.Options)
{
    public override ICommand Command => window.OpenOptionsCommand;
    public override string? InputGesture => "Ctrl+Alt+O";

    public override Task<bool> IsEnabledAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection) =>
        Task.FromResult(window.OpenOptionsCommand.CanExecute(null));

    public override Task ExecuteAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (window.OpenOptionsCommand.CanExecute(null))
        {
            window.OpenOptionsCommand.Execute(null);
        }

        return Task.CompletedTask;
    }
}
