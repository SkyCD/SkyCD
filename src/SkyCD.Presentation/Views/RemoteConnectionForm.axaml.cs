using System;
using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using SkyCD.Presentation.ViewModels;

namespace SkyCD.Presentation.Views;

/// <summary>Reusable connection form for plugins that use the standard remote scan inputs.</summary>
public partial class RemoteConnectionForm : UserControl
{
    private AddToListDialogViewModel? viewModel;

    public RemoteConnectionForm()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
        AttachedToVisualTree += (_, _) => SetViewModel(DataContext as AddToListDialogViewModel);
        DetachedFromVisualTree += (_, _) => SetViewModel(null);
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        if (VisualRoot is not null)
        {
            SetViewModel(DataContext as AddToListDialogViewModel);
        }
    }

    private void SetViewModel(AddToListDialogViewModel? next)
    {
        if (ReferenceEquals(viewModel, next))
        {
            return;
        }

        if (viewModel is not null)
        {
            viewModel.PropertyChanged -= OnViewModelPropertyChanged;
        }

        viewModel = next;
        if (viewModel is not null)
        {
            viewModel.PropertyChanged += OnViewModelPropertyChanged;
        }

        RefreshProtocolControls();
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AddToListDialogViewModel.InternetProtocol))
        {
            RefreshProtocolControls();
        }
    }

    private void RefreshProtocolControls()
    {
        var (fields, actions) = viewModel?.CreateInternetConnectionUi() ?? (null, null);
        ProtocolFields.Content = fields;
        ProtocolActions.Content = actions;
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
