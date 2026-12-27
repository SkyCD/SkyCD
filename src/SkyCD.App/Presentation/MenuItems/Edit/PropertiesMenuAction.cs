using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.Database.Catalog.Items;
using SkyCD.Presentation.Localization;

namespace SkyCD.Presentation.MenuItems.Edit;

internal sealed class PropertiesMenuAction(MainWindowViewModel window, bool mainMenu)
    : BuiltInMenuItem("skycd.properties", TextKeys.Properties)
{
    public override ICommand Command => window.OpenPropertiesCommand;
    public override string? InputGesture => mainMenu ? "Alt+Enter" : null;

    public override Task<bool> IsEnabledAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection) =>
        Task.FromResult(window.OpenPropertiesCommand.CanExecute(null));

    public override Task ExecuteAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (window.OpenPropertiesCommand.CanExecute(null))
        {
            window.OpenPropertiesCommand.Execute(null);
        }

        return Task.CompletedTask;
    }
}
