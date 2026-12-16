using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using DryIoc;
using SkyCD.App.Views;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Services;
using SkyCD.TestSupport;
using Xunit;
using StatusBarControl = SkyCD.UI.Controls.StatusBar.StatusBar;

namespace SkyCD.UI.Tests;

public sealed class PluginStatusBarTests
{
    [AvaloniaFact]
    public void TemporaryStatusRestoresTheHostDisplay()
    {
        using var sandbox = new AppDataSandbox();
        using var services = SkyCD.App.App.CreateAppServiceProvider();
        using var viewModel = MainWindowViewModel.CreateForInMemoryCatalog([]);
        var window = services.Resolve<MainWindow>();
        window.DataContext = viewModel;
        window.Show();
        try
        {
            var bar = window.FindControl<StatusBarControl>("MainStatusBar")!;
            var service = SkyCD.Core.DependencyInjection.ServiceProvider.ResolveHost<IStatusBarService>();
            var originalText = bar.StatusText;
            var originalProgress = bar.IsProgressVisible;

            using (service.ShowText("Plugin activity"))
            using (var progress = service.ShowProgress("Scanning"))
            {
                progress.Report(0.42);
                Dispatcher.UIThread.RunJobs();

                Assert.Equal("Plugin activity", bar.StatusText);
                Assert.Equal("Scanning", bar.ProgressText);
                Assert.True(bar.IsProgressVisible);
                Assert.Equal(42, bar.ProgressValue);
            }

            Dispatcher.UIThread.RunJobs();
            Assert.Equal(originalText, bar.StatusText);
            Assert.Equal(originalProgress, bar.IsProgressVisible);
        }
        finally
        {
            window.DataContext = null;
            window.Close();
        }
    }
}
