using SkyCD.App.DependencyInjection;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DryIoc;
using SkyCD.App.Views;
using SkyCD.Presentation.ViewModels;
using SkyCD.App.StatusBar;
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
        using var services = AppContainer.CreateContainer(AppContainerKind.Desktop);
        using var viewModel = MainWindowViewModel.CreateForInMemoryCatalog([]);
        var window = services.Resolve<MainWindow>();
        window.DataContext = viewModel;
        window.Show();
        try
        {
            var bar = window.FindControl<StatusBarControl>("MainStatusBar")!;
            var service = SkyCD.App.DependencyInjection.ServiceProvider.ResolveHost<DesktopStatusBarService>();
            var originalText = bar.StatusText;
            var originalProgress = bar.IsProgressVisible;
            var originalMaximum = bar.ProgressMax;
            var progressBar = bar.GetVisualDescendants().OfType<ProgressBar>().Single();

            using (service.ShowMessage("Plugin activity"))
            using (var progress = service.ShowProgress(80, "Scanning"))
            {
                progress.Report(42);
                Dispatcher.UIThread.RunJobs();

                Assert.Equal("Plugin activity", bar.StatusText);
                Assert.Equal("Scanning", bar.ProgressText);
                Assert.True(bar.IsProgressVisible);
                Assert.Equal(42, bar.ProgressValue);
                Assert.Equal(80, bar.ProgressMax);
                Assert.False(progressBar.IsIndeterminate);

                using (service.ShowProgress(text: "Connecting"))
                {
                    Dispatcher.UIThread.RunJobs();
                    Assert.True(progressBar.IsIndeterminate);
                    Assert.Equal("Connecting", bar.ProgressText);
                }

                Dispatcher.UIThread.RunJobs();
                Assert.False(progressBar.IsIndeterminate);
                Assert.Equal(80, bar.ProgressMax);
                Assert.Equal(42, bar.ProgressValue);
            }

            Dispatcher.UIThread.RunJobs();
            Assert.Equal(originalText, bar.StatusText);
            Assert.Equal(originalProgress, bar.IsProgressVisible);
            Assert.Equal(originalMaximum, bar.ProgressMax);
        }
        finally
        {
            window.DataContext = null;
            window.Close();
        }
    }
}
