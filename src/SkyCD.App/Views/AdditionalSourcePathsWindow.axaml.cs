using Avalonia.Controls;
using Avalonia.Interactivity;
using SkyCD.Presentation.ViewModels;

namespace SkyCD.App.Views;

/// <summary>Collects alternate volume roots for an entry that is missing from its recorded source.</summary>
public sealed partial class AdditionalSourcePathsWindow : Window
{
    public AdditionalSourcePathsWindow()
    {
        InitializeComponent();
    }

    private void OnOkClicked(object? sender, RoutedEventArgs e)
    {
        if (DataContext is SourcePathsDialogViewModel viewModel && viewModel.TryCollectPaths(out _))
        {
            Close(true);
        }
    }

    private void OnCancelClicked(object? sender, RoutedEventArgs e) => Close(false);
}
