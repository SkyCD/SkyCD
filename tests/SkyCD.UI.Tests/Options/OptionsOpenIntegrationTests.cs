using SkyCD.App.DependencyInjection;
using System;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using DryIoc;
using SkyCD.App.Views;
using SkyCD.Presentation.ViewModels;
using SkyCD.TestSupport;
using Xunit;

namespace SkyCD.UI.Tests;

/// <summary>
/// Issue #2557: Options is wired with services that only exist in the app-scope container, so opening the
/// dialog is the check that they are reachable from the window the container built.
/// </summary>
public sealed class OptionsOpenIntegrationTests
{
    [AvaloniaFact]
    public void OpenOptions_ShowsTheDialogWithoutAServiceResolutionFailure()
    {
        using var sandbox = new AppDataSandbox();
        using var services = AppContainer.CreateContainer(AppContainerKind.Desktop);
        using var viewModel = MainWindowViewModel.CreateForInMemoryCatalog([]);
        var window = services.Resolve<MainWindow>();
        window.DataContext = viewModel;
        window.Show();
        try
        {
            viewModel.OpenOptionsCommand.Execute(null);
            RunJobs();

            var options = Assert.IsType<OptionsWindow>(Assert.Single(window.OwnedWindows));
            Assert.DoesNotContain("UnableToResolve", viewModel.StatusText ?? string.Empty, StringComparison.Ordinal);

            options.Close();
            RunJobs();
            Assert.Empty(window.OwnedWindows);
        }
        finally
        {
            window.DataContext = null;
            window.Close();
        }
    }

    private static void RunJobs()
    {
        for (var pass = 0; pass < 50; pass++)
        {
            Dispatcher.UIThread.RunJobs();
        }
    }
}
