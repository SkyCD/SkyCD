using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.Database.Catalog.Items;
using SkyCD.Presentation.Localization;
using SkyCD.Presentation.ViewModels;
using SkyCD.UI.Localization;
using Avalonia.Controls;

namespace SkyCD.Presentation.MenuItems.View;

internal sealed class DetailsColumnVisibilityMenuAction(ICommand command, DetailsColumnDefinition definition)
    : BuiltInMenuItem($"skycd.details-column-visibility.{definition.Id}", command, string.Empty)
{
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
        Task.FromResult(Enabled && Command.CanExecute(Parameter));

    public override Task ExecuteAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (Enabled && Command.CanExecute(Parameter)) Command.Execute(Parameter);
        return Task.CompletedTask;
    }
}
