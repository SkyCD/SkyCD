using System;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using SkyCD.Presentation.ViewModels;

namespace SkyCD.Presentation.Views;

/// <summary>Reusable connection form for plugins that use the standard remote scan inputs.</summary>
public partial class RemoteConnectionForm : UserControl
{
    public RemoteConnectionForm()
    {
        InitializeComponent();
    }

    private void OnValidationFieldLostFocus(object? sender, RoutedEventArgs e)
    {
        if (sender is not Control { Tag: string field } control || DataContext is not AddToListDialogViewModel vm ||
            !Enum.TryParse<AddToListDialogViewModel.ValidationTarget>(field, out var target))
        {
            return;
        }

        var mode = vm.SourceMode;
        Dispatcher.UIThread.Post(() =>
        {
            if (DataContext == vm && vm.SourceMode == mode && control.IsEffectivelyVisible &&
                !control.IsKeyboardFocusWithin)
            {
                vm.ValidateField(target);
            }
        });
    }
}
