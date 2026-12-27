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

internal sealed class DetailsColumnVisibilityMenuAction(ILocalizationService localizer, MainWindowViewModel window, DetailsColumnDefinition definition)
    : BuiltInMenuItem($"skycd.details-column-visibility.{definition.Id}", string.Empty, localizer)
{
    public override bool CanExecuteInMenu => Enabled;
    public override string? Description => Localizer.Format(definition.IsRequired
        ? "core.menu.commands.required_column"
        : "core.menu.commands.column_visibility", MnemonicText.Strip(Title));
    public override string? Key => "details_column_" + definition.Id;
    public override string Title => GetTitle(definition);
    public override bool Enabled => !definition.IsRequired;
    public override object? Parameter => definition.Id;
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

        Run();
        return Task.CompletedTask;
    }
    internal void Run()
    {
        if (!definition.IsRequired && window.FindDetailsColumnSetting(definition.Id) is { } setting)
        {
            setting.IsVisible = !setting.IsVisible;
            window.NotifyDetailsColumnVisibilityChanged();
        }
    }
}
