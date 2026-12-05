using System;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using SkyCD.Presentation.ViewModels;
using SkyCD.UI.Localization;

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

    private async void OnBrowseClicked(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: SourcePathRowViewModel row })
        {
            return;
        }

        IStorageFolder? suggestedStartLocation = null;
        var current = row.Path?.Trim();
        if (!string.IsNullOrEmpty(current))
        {
            try
            {
                suggestedStartLocation = await StorageProvider.TryGetFolderFromPathAsync(current);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                // A folder the storage provider cannot open only leaves the picker on its default location.
            }
        }

        var picked = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = LocalizationService.Current.Get(UiKeys.BrowseSourcePath),
            AllowMultiple = false,
            SuggestedStartLocation = suggestedStartLocation
        });
        if (picked.FirstOrDefault()?.TryGetLocalPath() is { Length: > 0 } path)
        {
            row.Path = path;
        }
    }
}
