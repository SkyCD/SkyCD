using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using SkyCD.Presentation.ViewModels;

namespace SkyCD.App.Views;

public partial class AdvancedCatalogFindWindow : Window
{
    public AdvancedCatalogFindWindow()
    {
        InitializeComponent();
        ResultsList.AddHandler(InputElement.KeyDownEvent, OnResultsKeyDown, RoutingStrategies.Tunnel);
        Closed += (_, _) => (DataContext as AdvancedCatalogFindDialogViewModel)?.Dispose();
    }

    private void OnResultsDoubleTapped(object? sender, TappedEventArgs e)
    {
        var source = e.Source as Visual;
        var row = source as ListBoxItem ?? source?.FindAncestorOfType<ListBoxItem>();
        if (row?.Content is CatalogFindResult result && ResultsList.ContainerFromItem(result) == row)
        {
            e.Handled = OpenResult(result);
        }
    }

    private void OnResultsKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || e.KeyModifiers != KeyModifiers.None) return;
        e.Handled = OpenResult();
    }

    private void OnOpenResultClicked(object? sender, RoutedEventArgs e) => OpenResult();

    private bool OpenResult(CatalogFindResult? result = null)
    {
        if (DataContext is AdvancedCatalogFindDialogViewModel vm)
        {
            result ??= vm.SelectedResult;
            if (vm.NavigateToResultCommand.CanExecute(result))
            {
                vm.NavigateToResultCommand.Execute(result);
                Close(true);
                return true;
            }
        }

        return false;
    }

    private void OnCloseClicked(object? sender, RoutedEventArgs e)
    {
        Close(false);
    }
}
