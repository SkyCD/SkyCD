using System;
using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using SkyCD.Presentation.ViewModels;
using SkyCD.UI.Controls.Toolbars;

namespace SkyCD.App.Views;

public sealed class CommandStatusHint : AvaloniaObject
{
    public static readonly AttachedProperty<bool> EnabledProperty =
        AvaloniaProperty.RegisterAttached<CommandStatusHint, Control, bool>("Enabled");

    private static readonly ConditionalWeakTable<Control, CommandStatusHint> Hints = new();
    private MainWindowViewModel? activeViewModel;
    private bool keyboardFocus;

    static CommandStatusHint() => EnabledProperty.Changed.AddClassHandler<Control>(OnEnabledChanged);

    private CommandStatusHint()
    {
    }

    public static bool GetEnabled(Control control) => control.GetValue(EnabledProperty);

    public static void SetEnabled(Control control, bool value) => control.SetValue(EnabledProperty, value);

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

    private void OnPointerEntered(object? sender, PointerEventArgs args)
    {
        keyboardFocus = false;
        Show((Control)sender!);
    }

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
            MenuItem { Command: { } command, Header: string label } menuItem =>
                viewModel.DescribeCommand(command, RemoveMnemonic(label), (menuItem.DataContext as MainMenuItemViewModel)?.Description),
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
