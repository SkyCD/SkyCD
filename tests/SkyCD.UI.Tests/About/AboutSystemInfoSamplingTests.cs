using SkyCD.Presentation.Localization;
using System.Globalization;
using System.Linq;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SkyCD.App.Views;
using SkyCD.Presentation.ViewModels;
using SkyCD.UI.Localization;
using Xunit;

namespace SkyCD.UI.Tests;

/// <summary>
/// Issue #1147: the System info tab samples only while it is selected, so a hidden tab does not
/// keep a metrics subscription and process probes running.
/// </summary>
public sealed class AboutSystemInfoSamplingTests
{
    [AvaloniaTheory]
    [InlineData("en")]
    [InlineData("lt")]
    public void About_SystemMetersExposeLocalizedAutomationNames(string cultureName)
    {
        var localization = LocalizationService.Current;
        var previousCulture = localization.CurrentCulture;
        localization.SetCulture(CultureInfo.GetCultureInfo(cultureName));
        var viewModel = new AboutDialogViewModel();
        viewModel.RestoreSelectedTab(AboutDialogViewModel.SystemInfoTabKey);
        var window = Show(new AboutWindow { DataContext = viewModel });
        try
        {
            var meters = window.GetVisualDescendants().OfType<ProgressBar>().ToArray();
            Assert.Equal(2, meters.Length);
            Assert.Equal(localization.Get(AppUiKeys.Cpu), ControlAutomationPeer.CreatePeerForElement(meters[0]).GetName());
            Assert.Equal(localization.Get(AppUiKeys.Memory), ControlAutomationPeer.CreatePeerForElement(meters[1]).GetName());
        }
        finally
        {
            window.Close();
            localization.SetCulture(previousCulture);
        }
    }

    [AvaloniaFact]
    public void About_SamplesSystemInfoOnlyWhileTheTabIsSelected()
    {
        var viewModel = new AboutDialogViewModel();
        var window = Show(new AboutWindow { DataContext = viewModel });
        try
        {
            Assert.False(window.IsSystemInfoSampling);

            viewModel.RestoreSelectedTab(AboutDialogViewModel.SystemInfoTabKey);
            Dispatcher.UIThread.RunJobs();
            Assert.True(window.IsSystemInfoSampling);

            viewModel.RestoreSelectedTab(AboutDialogViewModel.AboutStoryTabKey);
            Dispatcher.UIThread.RunJobs();
            Assert.False(window.IsSystemInfoSampling);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void About_UnsubscribesWhenClosedWithSystemInfoSelected()
    {
        var viewModel = new AboutDialogViewModel();
        viewModel.RestoreSelectedTab(AboutDialogViewModel.SystemInfoTabKey);
        var window = Show(new AboutWindow { DataContext = viewModel });

        try
        {
            Assert.True(window.IsSystemInfoSampling);
        }
        finally
        {
            window.Close();
        }

        Assert.False(window.IsSystemInfoSampling);
    }

    private static AboutWindow Show(Window window)
    {
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return (AboutWindow)window;
    }
}
