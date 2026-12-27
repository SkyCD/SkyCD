using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using CommunityToolkit.Mvvm.Input;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.Database.Catalog.Items;
using SkyCD.SDK.UI.Menu;

namespace SkyCD.Presentation.MenuItems;

internal interface IBuiltInMenuItem : IMenuItem
{
    internal const string Edit = "Edit";
    internal const string Browser = "skycd.browser";
    internal const string Tree = "skycd.tree";

    bool CanExecuteInMenu { get; }
    object? Parameter { get; }
    string? InputGesture { get; }
    string? HotKey => null;
    string? Key => CommandId;
    object? DisplayIcon => null;
    bool Enabled => true;
    bool Checked => false;
    MenuItemToggleType ToggleType => MenuItemToggleType.None;

    Task<bool> IMenuItem.IsEnabledAsync(ICatalog catalog) => IsEnabledAsync(catalog, []);

    Task IMenuItem.ExecuteAsync(ICatalog catalog, CancellationToken cancellationToken) =>
        ExecuteAsync(catalog, [], cancellationToken);
}

// Each row configures its own action instance before it is added to a menu.
internal interface IContextualMenuItem : IBuiltInMenuItem
{
}

internal static class BuiltInMenuItemPresentation
{
    internal static MainMenuItemViewModel ToMenuItem(this IBuiltInMenuItem item, MainWindowViewModel catalogViewModel) => new()
    {
        Key = item.Key,
        Header = item.Title,
        Description = item.Description,
        Icon = item.DisplayIcon,
        BuiltInItem = item,
        Command = new AsyncRelayCommand(token => catalogViewModel.ExecuteBuiltInMenuItemAsync(item, token),
            () => catalogViewModel.CanExecuteBuiltInMenuItem(item)),
        CommandParameter = item.Parameter,
        InputGesture = item.InputGesture,
        HotKey = item.HotKey,
        IsEnabled = item.Enabled,
        IsChecked = item.Checked,
        ToggleType = item.ToggleType
    };
}
