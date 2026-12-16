using System;
using SkyCD.App.StatusBar;
using Xunit;

namespace SkyCD.App.Tests;

public sealed class DesktopStatusBarServiceTests
{
    [Fact]
    public void TextScopesRestoreThePreviousDisplay()
    {
        var service = new DesktopStatusBarService();
        using var first = service.ShowMessage("First");
        using var second = service.ShowMessage("Second");

        Assert.Equal("Second", service.GetDisplay().Text);

        second.Dispose();
        Assert.Equal("First", service.GetDisplay().Text);

        first.Dispose();
        Assert.Null(service.GetDisplay().Text);
    }

    [Fact]
    public void ProgressScopesRestoreThePreviousProgress()
    {
        var service = new DesktopStatusBarService();
        using var first = service.ShowProgress(80, "Scanning");
        first.Report(25);
        using var second = service.ShowProgress(50, "Exporting");
        second.Report(45);

        Assert.Equal((45d, 50d, "Exporting"), (service.GetDisplay().Progress, service.GetDisplay().Maximum, service.GetDisplay().ProgressText));
        second.Dispose();

        Assert.Equal((25d, 80d, "Scanning"), (service.GetDisplay().Progress, service.GetDisplay().Maximum, service.GetDisplay().ProgressText));
        first.Dispose();
        first.Report(1);
        Assert.Null(service.GetDisplay().Progress);
    }

    [Fact]
    public void IndeterminateProgressIgnoresReports()
    {
        var service = new DesktopStatusBarService();
        using var progress = service.ShowProgress(text: "Connecting");
        progress.Report(200);

        Assert.Equal(0d, service.GetDisplay().Progress);
        Assert.Null(service.GetDisplay().Maximum);
    }

    [Fact]
    public void ProgressRejectsInvalidMaximumAndOutOfRangeReports()
    {
        var service = new DesktopStatusBarService();
        Assert.Throws<ArgumentOutOfRangeException>(() => service.ShowProgress(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => service.ShowProgress(double.PositiveInfinity));

        using var progress = service.ShowProgress(10);
        Assert.Throws<ArgumentOutOfRangeException>(() => progress.Report(11));
    }
}
