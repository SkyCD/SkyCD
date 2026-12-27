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

internal sealed class DetailsColumnVisibilityMenuAction(ILocalizationService localizer, MainWindowViewModel catalogViewModel)
    : BuiltInMenuItem("skycd.details-column-visibility", string.Empty, localizer), IContextualMenuItem
{
    private DetailsColumnDefinition? definition;

    internal DetailsColumnVisibilityMenuAction ForColumn(DetailsColumnDefinition column)
    {
        definition = column;
        return this;
    }

    public override string CommandId => definition is { } column ? $"skycd.details-column-visibility.{column.Id}" : base.CommandId;
    public override bool CanExecuteInMenu => Enabled;
    public override string? Description => Localizer.Format(definition?.IsRequired == true
        ? "core.menu.commands.required_column"
        : "core.menu.commands.column_visibility", MnemonicText.Strip(Title));
    public override string? Key => definition is { } column ? "details_column_" + column.Id : null;
    public override string Title => definition is { } column ? GetTitle(column) : string.Empty;
    public override bool Enabled => definition is { IsRequired: false };
    public override object? Parameter => definition?.Id;
    public override MenuItemToggleType ToggleType => MenuItemToggleType.CheckBox;

    internal void UpdatePresentation(MainMenuItemViewModel item, DetailsColumnDefinition definition, bool isVisible)
    {
        item.Header = GetTitle(definition);
        item.IsEnabled = !definition.IsRequired;
        item.IsChecked = isVisible;
    }

    private string GetTitle(DetailsColumnDefinition definition)
    {
        var header = Localizer.Get(definition.HeaderKey);
        return definition.IsRequired
            ? Localizer.Format(AppUiKeys.DetailsColumnRequiredHeader, header)
            : header;
    }

    public override Task<bool> IsEnabledAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection) =>
        Task.FromResult(CanExecuteInMenu);

    public override Task ExecuteAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!CanExecuteInMenu) return Task.CompletedTask;

        ToggleColumnVisibility();
        return Task.CompletedTask;
    }
    internal void ToggleColumnVisibility()
    {
        if (definition is { IsRequired: false } column && catalogViewModel.FindDetailsColumnSetting(column.Id) is { } setting)
        {
            setting.IsVisible = !setting.IsVisible;
            catalogViewModel.NotifyDetailsColumnVisibilityChanged();
        }
    }
}
