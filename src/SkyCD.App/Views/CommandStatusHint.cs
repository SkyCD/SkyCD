using System;
using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using SkyCD.Presentation.ViewModels;
using SkyCD.UI.Controls.Toolbars;
using SkyCD.UI.Localization;

namespace SkyCD.App.Views;

public sealed class CommandStatusHint : AvaloniaObject
{
    public static readonly AttachedProperty<bool> EnabledProperty =
        AvaloniaProperty.RegisterAttached<CommandStatusHint, Control, bool>("Enabled");

    public static readonly AttachedProperty<string?> DescriptionProperty =
        AvaloniaProperty.RegisterAttached<CommandStatusHint, Control, string?>("Description");

    public static readonly AttachedProperty<bool> TrackDisabledItemsProperty =
        AvaloniaProperty.RegisterAttached<CommandStatusHint, Control, bool>("TrackDisabledItems");

    private static readonly ConditionalWeakTable<Control, CommandStatusHint> Hints = new();
    private MainWindowViewModel? activeViewModel;
    private bool keyboardFocus;

    static CommandStatusHint()
    {
        EnabledProperty.Changed.AddClassHandler<Control>(OnEnabledChanged);
        TrackDisabledItemsProperty.Changed.AddClassHandler<Control>(OnTrackDisabledItemsChanged);
    }

    private CommandStatusHint()
    {
    }

    public static bool GetEnabled(Control control) => control.GetValue(EnabledProperty);

    public static void SetEnabled(Control control, bool value) => control.SetValue(EnabledProperty, value);

    public static string? GetDescription(Control control) => control.GetValue(DescriptionProperty);

    public static void SetDescription(Control control, string? value) => control.SetValue(DescriptionProperty, value);

    private static void OnEnabledChanged(Control control, AvaloniaPropertyChangedEventArgs args)
    {
        if (args.GetNewValue<bool>())
        {
            var hint = Hints.GetValue(control, _ => new CommandStatusHint());
            control.PointerEntered += hint.OnPointerEntered;
            control.PointerExited += hint.OnPointerExited;
            control.AddHandler(InputElement.GotFocusEvent, hint.OnGotFocus, handledEventsToo: true);
            control.AddHandler(InputElement.LostFocusEvent, hint.OnLostFocus, handledEventsToo: true);
            control.DetachedFromVisualTree += hint.OnDetached;
        }
        else if (Hints.TryGetValue(control, out var hint))
        {
            control.PointerEntered -= hint.OnPointerEntered;
            control.PointerExited -= hint.OnPointerExited;
            control.RemoveHandler(InputElement.GotFocusEvent, hint.OnGotFocus);
            control.RemoveHandler(InputElement.LostFocusEvent, hint.OnLostFocus);
            control.DetachedFromVisualTree -= hint.OnDetached;
            hint.Clear();
            Hints.Remove(control);
        }
    }

    public static bool GetTrackDisabledItems(Control control) => control.GetValue(TrackDisabledItemsProperty);

    public static void SetTrackDisabledItems(Control control, bool value) => control.SetValue(TrackDisabledItemsProperty, value);

    private static void OnTrackDisabledItemsChanged(Control control, AvaloniaPropertyChangedEventArgs args)
    {
        if (args.GetNewValue<bool>())
        {
            var hover = new DisabledMenuHover();
            control.AddHandler(InputElement.PointerMovedEvent, hover.OnPointerMoved, handledEventsToo: true);
            control.PointerExited += hover.OnPointerExited;
            control.DetachedFromVisualTree += hover.OnDetached;
            DisabledMenuHovers.Add(control, hover);
        }
        else if (DisabledMenuHovers.TryGetValue(control, out var hover))
        {
            control.RemoveHandler(InputElement.PointerMovedEvent, hover.OnPointerMoved);
            control.PointerExited -= hover.OnPointerExited;
            control.DetachedFromVisualTree -= hover.OnDetached;
            hover.Clear();
            DisabledMenuHovers.Remove(control);
        }
    }

    private static readonly ConditionalWeakTable<Control, DisabledMenuHover> DisabledMenuHovers = new();

    private sealed class DisabledMenuHover
    {
        private MenuItem? currentItem;

        public void OnPointerMoved(object? sender, PointerEventArgs args)
        {
            var scope = (Control)sender!;
            // Disabled rows are visible to visual hit testing, while routed input goes to an enabled ancestor.
            var item = scope.GetVisualAt(args.GetPosition(scope))?.FindAncestorOfType<MenuItem>(includeSelf: true);
            var disabledItem = item is { IsEffectivelyEnabled: false } && GetEnabled(item) ? item : null;
            if (ReferenceEquals(currentItem, disabledItem))
            {
                return;
            }

            Clear();
            if (disabledItem is not null && Hints.TryGetValue(disabledItem, out var hint))
            {
                currentItem = disabledItem;
                hint.Show(disabledItem);
            }
        }

        public void OnPointerExited(object? sender, PointerEventArgs args) => Clear();

        public void OnDetached(object? sender, VisualTreeAttachmentEventArgs args) => Clear();

        public void Clear()
        {
            if (currentItem is not null && Hints.TryGetValue(currentItem, out var hint))
            {
                hint.Clear();
            }

            currentItem = null;
        }
    }

    private void OnPointerEntered(object? sender, PointerEventArgs args) => Show((Control)sender!);

    private void OnPointerExited(object? sender, PointerEventArgs args)
    {
        if (!keyboardFocus)
        {
            Clear();
        }
    }

    private void OnGotFocus(object? sender, FocusChangedEventArgs args)
    {
        if (ReferenceEquals(sender, args.Source) && args.NavigationMethod != NavigationMethod.Pointer)
        {
            keyboardFocus = true;
            Show((Control)sender!);
        }
    }

    private void OnLostFocus(object? sender, RoutedEventArgs args)
    {
        if (sender is Control control && ReferenceEquals(sender, args.Source))
        {
            keyboardFocus = false;
            if (!control.IsPointerOver)
            {
                Clear();
            }
        }
    }

    private void OnDetached(object? sender, VisualTreeAttachmentEventArgs args)
    {
        keyboardFocus = false;
        Clear();
    }

    private void Show(Control control)
    {
        var root = TopLevel.GetTopLevel(control);
        while (root is PopupRoot popup)
        {
            root = popup.ParentTopLevel;
        }

        if (root?.DataContext is not MainWindowViewModel viewModel)
        {
            return;
        }

        var description = control switch
        {
            MenuItem { Header: string label } menuItem when label != "-" => DescribeMenuItem(viewModel, menuItem, RemoveMnemonic(label)),
            ClassicToolbarButton { Command: { } command, Text: { } label } button =>
                viewModel.DescribeCommand(command, RemoveMnemonic(label), button.Description),
            _ => null
        };
        if (!string.IsNullOrWhiteSpace(description))
        {
            activeViewModel = viewModel;
            viewModel.ShowCommandHint(this, description);
        }
    }

    private static string? DescribeMenuItem(MainWindowViewModel viewModel, MenuItem item, string label)
    {
        var description = GetDescription(item) ?? (item.DataContext as MainMenuItemViewModel)?.Description;
        if (item.Command is { } command)
        {
            return viewModel.DescribeCommand(command, label, RemoveMatchingMnemonic(description, label),
                item.CommandParameter);
        }

        return description ?? (item.HasSubMenu
            ? LocalizationService.Current.Format("core.text.CommandHintPluginMenu", label)
            : null);
    }

    private static string? RemoveMatchingMnemonic(string? description, string label) =>
        description is not null && string.Equals(RemoveMnemonic(description.Trim()), label, StringComparison.OrdinalIgnoreCase)
            ? null
            : description;

    private void Clear()
    {
        activeViewModel?.ClearCommandHint(this);
        activeViewModel = null;
    }

    private static string RemoveMnemonic(string label)
    {
        for (var index = 0; index < label.Length - 1; index++)
        {
            if (label[index] == '_')
            {
                return label.Remove(index, 1);
            }
        }

        return label;
    }
}
