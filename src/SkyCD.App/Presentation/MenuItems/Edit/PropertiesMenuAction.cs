using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.Database.Catalog.Items;
using SkyCD.Presentation.Localization;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.MenuItems.Edit;

internal sealed class PropertiesMenuAction(ILocalizationService localizer, MainWindowViewModel window, bool mainMenu)
    : BuiltInMenuItem("skycd.properties", TextKeys.Properties, localizer)
{
    public override bool CanExecuteInMenu => window.IsPropertiesEnabled;
    public override string? Description => Localizer.Get("core.menu.commands.properties");
    public override string? InputGesture => mainMenu ? "Alt+Enter" : null;

    public override Task<bool> IsEnabledAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection) =>
        Task.FromResult(CanExecuteInMenu);

    public override Task ExecuteAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!CanExecuteInMenu) return Task.CompletedTask;

        window.OpenProperties();
        return Task.CompletedTask;
    }
}
