using System;
using Avalonia.Controls;
using Avalonia.Interactivity;
using SkyCD.Plugin.Feature.GenDesc.ViewModels;

namespace SkyCD.Plugin.Feature.GenDesc.Views;

public partial class NfoSaveDialogView : UserControl
{
    private readonly Action? closeDialog;

    public NfoSaveDialogView()
    {
        InitializeComponent();
    }

    public NfoSaveDialogView(Action closeDialog)
        : this() => this.closeDialog = closeDialog;

    public NfoSaveDialogView(NfoSaveDialogViewModel viewModel, Action closeDialog)
        : this(closeDialog)
    {
        DataContext = viewModel;
    }

    private async void OnSaveClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not NfoSaveDialogViewModel viewModel)
        {
            return;
        }

        await viewModel.SaveAsync(TopLevel.GetTopLevel(this) is { } topLevel
            ? new AvaloniaGenDescFilePicker(topLevel)
            : null);
    }

    private void OnCloseClick(object? sender, RoutedEventArgs e) => closeDialog?.Invoke();
}
