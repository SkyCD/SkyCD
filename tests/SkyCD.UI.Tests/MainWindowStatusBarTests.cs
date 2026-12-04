using System;
using System.Threading.Tasks;
using Avalonia.Headless.XUnit;
using SkyCD.Presentation.ViewModels;
using Xunit;

namespace SkyCD.UI.Tests;

public sealed class MainWindowStatusBarTests
{
    [AvaloniaTheory]
    [InlineData("Details", "List")]
    [InlineData("Details", "Details")]
    public async Task LatestViewModeConfirmationGetsItsOwnTimeout(string firstMode, string latestMode)
    {
        using var viewModel = MainWindowViewModel.CreateForInMemoryCatalog([]);
        var defaultStatus = viewModel.StatusText;

        viewModel.SetViewModeCommand.Execute(firstMode);
        var firstStatus = viewModel.StatusText;
        Assert.NotEqual(defaultStatus, firstStatus);

        await Task.Delay(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken);
        viewModel.SetViewModeCommand.Execute(latestMode);
        var latestStatus = viewModel.StatusText;
        Assert.NotEqual(defaultStatus, latestStatus);
        Assert.Equal(firstMode == latestMode, firstStatus == latestStatus);

        await Task.Delay(TimeSpan.FromSeconds(2.5), TestContext.Current.CancellationToken);
        Assert.Equal(latestStatus, viewModel.StatusText);

        await Task.Delay(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken);
        Assert.Equal(defaultStatus, viewModel.StatusText);
    }

    [AvaloniaFact]
    public async Task PendingConfirmationDoesNotClearLoadProgressOrAnError()
    {
        using var loading = MainWindowViewModel.CreateForInMemoryCatalog([]);
        using var failed = MainWindowViewModel.CreateForInMemoryCatalog([]);
        loading.SetViewModeCommand.Execute("Details");
        failed.SetViewModeCommand.Execute("Details");

        var previousStatus = loading.BeginCatalogLoad();
        loading.ReportCatalogLoadProgress(65);
        var progressStatus = loading.StatusText;
        Assert.NotEqual(previousStatus, progressStatus);
        loading.SetViewModeCommand.Execute("List");

        const string errorStatus = "The catalog is read-only.";
        failed.StatusText = errorStatus;

        await Task.Delay(TimeSpan.FromSeconds(4.5), TestContext.Current.CancellationToken);
        Assert.True(loading.IsProgressVisible);
        Assert.Equal(65, loading.ProgressValue);
        Assert.Equal(progressStatus, loading.StatusText);
        Assert.Equal(errorStatus, failed.StatusText);
    }
}
