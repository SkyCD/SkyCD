using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.Database.Catalog.Items;
using SkyCD.Presentation.Localization;
using SkyCD.Presentation.ViewModels;
using SkyCD.UI.Localization;
using Avalonia.Controls;

namespace SkyCD.Presentation.MenuItems.View;

internal sealed class DetailsColumnVisibilityMenuAction(MainWindowViewModel window, DetailsColumnDefinition definition)
    : BuiltInMenuItem($"skycd.details-column-visibility.{definition.Id}", string.Empty)
{
    public override bool CanExecuteInMenu => Enabled;
    public override string? Description => LocalizationService.Current.Format(definition.IsRequired
        ? "core.menu.commands.required_column"
        : "core.menu.commands.column_visibility", MnemonicText.Strip(Title));
    public override string? Key => "details_column_" + definition.Id;
    public override string Title => GetTitle(definition);
    public override bool Enabled => !definition.IsRequired;
    public override object? Parameter => definition.Id;
    public override MenuItemToggleType ToggleType => MenuItemToggleType.CheckBox;

    internal static void UpdatePresentation(MainMenuItemViewModel item, DetailsColumnDefinition definition, bool isVisible)
    {
        item.Header = GetTitle(definition);
        item.IsEnabled = !definition.IsRequired;
        item.IsChecked = isVisible;
    }

    private static string GetTitle(DetailsColumnDefinition definition) =>
        definition.IsRequired
            ? LocalizationService.Current.Format(AppUiKeys.DetailsColumnRequiredHeader, definition.Header)
            : definition.Header;

    public override Task<bool> IsEnabledAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection) =>
        Task.FromResult(CanExecuteInMenu);

    public override Task ExecuteAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!CanExecuteInMenu) return Task.CompletedTask;

        window.ToggleDetailsColumn(definition.Id);
        return Task.CompletedTask;
    }
}
