using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.Database.Catalog.Items;
using Avalonia.Controls;
using CommunityToolkit.Mvvm.Input;
using SkyCD.Presentation.ViewModels;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.MenuItems.View;

internal sealed class ToolbarVisibilityMenuAction(MainWindowViewModel window, string toolbarId, string title, bool isChecked)
    : BuiltInMenuItem($"skycd.toolbar-visibility.{toolbarId}", string.Empty)
{
    public override ICommand Command { get; } = new RelayCommand(() => window.ToggleToolbarVisibility(toolbarId));
    public override string Title => title;
    public override string? Description => LocalizationService.Current.Format("core.menu.commands.toolbar_visibility", title);
    public override MenuItemToggleType ToggleType => MenuItemToggleType.CheckBox;
    public override bool Checked => isChecked;

    public override Task<bool> IsEnabledAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection) =>
        Task.FromResult(true);

    public override Task ExecuteAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        window.ToggleToolbarVisibility(toolbarId);
        return Task.CompletedTask;
    }
}
