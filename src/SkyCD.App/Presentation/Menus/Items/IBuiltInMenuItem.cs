using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.Database.Catalog.Items;
using SkyCD.SDK.UI;
using SkyCD.SDK.UI.Menu;

namespace SkyCD.Presentation.Menus.Items;

internal interface IBuiltInMenuItem : IPositionedMenuItem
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

internal static class MenuItemPresentation
{
    internal static byte[]? GetMenuArtwork(this IMenuItem item) =>
        item is not IUserInterfaceCommand { ShowIconInMenu: false } && item.Icon is { Length: > 0 } artwork
            ? artwork
            : null;

    internal static MainMenuItemViewModel Separator()
    {
        return new MainMenuItemViewModel { Header = "-" };
    }

    internal static IReadOnlyList<MainMenuItemViewModel> NormalizeMenuSeparators(IEnumerable<MainMenuItemViewModel> items)
    {
        var result = new List<MainMenuItemViewModel>();
        foreach (var item in items)
        {
            if (item.Header == "-" && (result.Count == 0 || result[^1].Header == "-"))
            {
                continue;
            }

            result.Add(item);
        }

        if (result.Count > 0 && result[^1].Header == "-")
        {
            result.RemoveAt(result.Count - 1);
        }

        return result;
    }

    internal static MainMenuItemViewModel ToMenuItem(this IBuiltInMenuItem item, MainWindowViewModel catalogViewModel) => new()
    {
        Key = item.Key,
        Header = item.Title,
        Description = item.Description,
        Icon = item.DisplayIcon ?? item.GetMenuArtwork(),
        BuiltInItem = item,
        Command = catalogViewModel.GetBuiltInMenuCommand(item),
        CommandParameter = item.Parameter,
        InputGesture = item.InputGesture,
        HotKey = item.HotKey,
        IsEnabled = item.Enabled,
        IsChecked = item.Checked,
        ToggleType = item.ToggleType
    };
}
