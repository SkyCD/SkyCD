using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SkyCD.Plugin.Feature.Locations.Models;
using SkyCD.UI.Configuration;

namespace SkyCD.Plugin.Feature.Locations.Views;

public partial class LocationsView : UserControl, IDeferredPluginSettings
{
    private LocationsManagerViewModel? boundViewModel;

    public LocationsView() => InitializeComponent();

    internal Action? ApplyLocationEdits { get; init; }

    int IDeferredPluginSettings.CommitOrder => int.MaxValue;

    public string? CommitPreparedSettings() =>
        ApplyLocationEdits is { } apply ? boundViewModel?.ApplyPreparedLocationEdits(apply) : null;

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (ReferenceEquals(boundViewModel, DataContext))
        {
            return;
        }

        if (boundViewModel is not null)
        {
            boundViewModel.MergeLocationsRequested -= OnMergeLocationsRequested;
            boundViewModel.LocationEditorRequested -= OnLocationEditorRequested;
        }

        boundViewModel = DataContext as LocationsManagerViewModel;
        if (boundViewModel is not null)
        {
            boundViewModel.MergeLocationsRequested += OnMergeLocationsRequested;
            boundViewModel.LocationEditorRequested += OnLocationEditorRequested;
        }
    }

    private void OnLocationsListDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (boundViewModel is not { } viewModel ||
            FindLocationRow(e.Source as Visual) is not { } row)
        {
            return;
        }

        viewModel.SelectedLocation = row;
        e.Handled = true;
        viewModel.EditLocationCommand.Execute(null);
    }

    private void OnLocationsListKeyDown(object? sender, KeyEventArgs e)
    {
        if (boundViewModel is { } viewModel && e.KeyModifiers == KeyModifiers.None &&
            e.Key is Key.F2 or Key.Enter && viewModel.EditLocationCommand.CanExecute(null))
        {
            e.Handled = true;
            viewModel.EditLocationCommand.Execute(null);
        }
    }

    private async void OnLocationEditorRequested(LocationRow? row)
    {
        if (boundViewModel is not { } viewModel || TopLevel.GetTopLevel(this) is not Window owner)
        {
            return;
        }

        var dialog = new LocationEditorWindow(row?.Name, viewModel.GetGeography(row),
            (name, geography) => viewModel.SaveLocation(row, name, geography));
        await dialog.ShowDialog(owner);
    }

    private async void OnMergeLocationsRequested(object? sender, EventArgs e)
    {
        if (boundViewModel is not { } viewModel ||
            viewModel.SelectedLocation is not { } source)
        {
            return;
        }

        var destinations = viewModel.GetMergeDestinations(source);
        if (destinations.Count == 0 || TopLevel.GetTopLevel(this) is not Window owner)
        {
            return;
        }

        var dialog = new MergeLocationsWindow(new MergeLocationsDialogViewModel(source, destinations));
        if (await dialog.ShowDialog<LocationRow?>(owner) is { } target)
        {
            viewModel.ConfirmMergeLocations(source, target);
        }

        FocusLocationsList();
    }

    private void FocusLocationsList() =>
        Dispatcher.UIThread.Post(() => LocationsList.Focus(), DispatcherPriority.Input);

    private static LocationRow? FindLocationRow(Visual? source)
    {
        for (var visual = source; visual is not null; visual = visual.GetVisualParent())
        {
            if (visual.DataContext is LocationRow row)
            {
                return row;
            }
        }

        return null;
    }
}
