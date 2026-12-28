using System.Collections.Generic;
using System.Windows.Input;
using Avalonia.Controls;
using CommunityToolkit.Mvvm.ComponentModel;
using SkyCD.SDK.UI.Menu;
using SkyCD.Presentation.Menus.Items;

namespace SkyCD.Presentation.ViewModels;

public sealed partial class MainMenuItemViewModel : ObservableObject
{
    public string? Key { get; init; }

    internal IBuiltInMenuItem? BuiltInItem { get; init; }
    internal IMenuItem? PluginItem { get; init; }
    internal bool FromContextMenu { get; init; }

    [ObservableProperty] private string header = string.Empty;

    public string? Description { get; init; }

    public string? HotKey { get; init; }

    public string? InputGesture { get; init; }

    public ICommand? Command { get; init; }

    public object? CommandParameter { get; init; }

    [ObservableProperty] private object? icon;

    public MenuItemToggleType ToggleType { get; init; }

    [ObservableProperty] private bool isChecked;

    [ObservableProperty] private bool isEnabled = true;

    [ObservableProperty] private bool isVisible = true;

    [ObservableProperty] private IReadOnlyList<MainMenuItemViewModel> items = [];
}
