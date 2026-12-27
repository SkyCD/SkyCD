using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.Database.Catalog.Items;
using Avalonia.Controls;
using SkyCD.Presentation.ViewModels;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.MenuItems.View;

internal sealed class ToolbarVisibilityMenuAction(MainWindowViewModel window, string toolbarId, string title, bool isChecked)
    : BuiltInMenuItem($"skycd.toolbar-visibility.{toolbarId}", string.Empty)
{
    public override string Title => title;
    public override string? Description => LocalizationService.Current.Format("core.menu.commands.toolbar_visibility", title);
    public override MenuItemToggleType ToggleType => MenuItemToggleType.CheckBox;
    public override bool Checked => isChecked;

    public override Task<bool> IsEnabledAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection) =>
        Task.FromResult(CanExecuteInMenu);

    public override Task ExecuteAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        window.ToggleToolbarVisibility(toolbarId);
        return Task.CompletedTask;
    }
}
