using SkyCD.App.StatusBar;
using Xunit;

namespace SkyCD.App.Tests;

public sealed class DesktopStatusBarServiceTests
{
    [Fact]
    public void TextScopesRestoreThePreviousDisplay()
    {
        var service = new DesktopStatusBarService();
        using var first = service.ShowText("First");
        using var second = service.ShowText("Second");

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
        using var first = service.ShowProgress("Scanning");
        first.Report(0.25);
        using var second = service.ShowProgress("Exporting");
        second.Report(0.75);

        Assert.Equal((0.75, "Exporting"), (service.GetDisplay().Progress, service.GetDisplay().ProgressText));
        second.Dispose();

        Assert.Equal((0.25, "Scanning"), (service.GetDisplay().Progress, service.GetDisplay().ProgressText));
        first.Dispose();
        first.Report(1);
        Assert.Null(service.GetDisplay().Progress);
    }
}
