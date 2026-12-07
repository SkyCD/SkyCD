using System;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using SkyCD.Plugin.Feature.GenDesc.ViewModels;

namespace SkyCD.Plugin.Feature.GenDesc.Views;

public partial class DescriptionDialogView : UserControl
{
    private readonly Action? closeDialog;

    public DescriptionDialogView()
    {
        InitializeComponent();
    }

    public DescriptionDialogView(Action closeDialog)
        : this() => this.closeDialog = closeDialog;

    public DescriptionDialogView(string title, string text, Action closeDialog)
        : this(closeDialog)
    {
        DataContext = new DescriptionDialogViewModel(title, text);
    }

    private async void OnCopyClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not DescriptionDialogViewModel viewModel || TopLevel.GetTopLevel(this)?.Clipboard is not { } clipboard)
        {
            return;
        }

        await clipboard.SetTextAsync(viewModel.Text);
        viewModel.MarkCopied();
    }

    private void OnCloseClick(object? sender, RoutedEventArgs e) => closeDialog?.Invoke();
}
