using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using SkyCD.App.Views;
using SkyCD.Presentation.Scanning;
using SkyCD.Presentation.ViewModels;
using SkyCD.UI.Controls.Inputs;
using Xunit;

namespace SkyCD.UI.Tests;

public sealed class AddToListLoadingTests
{
    [AvaloniaFact]
    public async Task DialogCanChangeSourcesWhileDrivesLoadAndShowsPickerWhenReady()
    {
        var provider = new DelayedDriveProvider();
        using var viewModel = new AddToListDialogViewModel(provider, deferDriveEnumeration: true);
        var window = new AddToListWindow { DataContext = viewModel };
        var driveLoaded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        viewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(viewModel.SelectedDrive) && viewModel.SelectedDrive is not null)
            {
                driveLoaded.TrySetResult();
            }
        };

        window.Show();
        try
        {
            await provider.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            var indicator = window.FindControl<ProgressBar>("DriveLoadingIndicator")!;
            var picker = window.FindControl<LabeledSelect>("MediaDriveComboBox")!;
            Assert.True(indicator.IsVisible);
            Assert.False(picker.IsVisible);

            viewModel.SelectSourceCommand.Execute("Folder");
            Assert.True(viewModel.IsSourceFolder);
            viewModel.SelectSourceCommand.Execute("Media");
            viewModel.MediaName = "Test media";
            Assert.False(viewModel.ConfirmCommand.CanExecute(null));

            provider.Release.TrySetResult();
            await driveLoaded.Task.WaitAsync(TimeSpan.FromSeconds(5));

            Assert.False(indicator.IsVisible);
            Assert.True(picker.IsVisible);
            Assert.Equal(provider.Drive, picker.SelectedValue);
            Assert.True(viewModel.ConfirmCommand.CanExecute(null));
        }
        finally
        {
            provider.Release.TrySetResult();
            window.Close();
        }
    }

    private sealed class DelayedDriveProvider : IMediaDriveProvider
    {
        public MediaDriveInfo Drive { get; } = new("test", "Test media", "/test", DriveType.Removable, true, 0, 0, 0);

        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public event EventHandler? DrivesChanged
        {
            add { }
            remove { }
        }

        public IReadOnlyList<MediaDriveInfo> GetSupportedDrives()
        {
            Started.TrySetResult();
            Release.Task.WaitAsync(TimeSpan.FromSeconds(10)).GetAwaiter().GetResult();
            return [Drive];
        }

        public MediaDriveInfo? GetDrive(string drivePathOrName) => Drive;

    }
}
