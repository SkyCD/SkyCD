using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using SkyCD.UI.Controls.Toolbars;
using Xunit;

namespace SkyCD.UI.Tests;

public sealed class ToolbarThemeTests
{
    [AvaloniaFact]
    public void ToolbarBackgroundFollowsWindowTheme()
    {
        var toolbar = new ClassicToolbar();
        var window = new Window { Content = toolbar, RequestedThemeVariant = ThemeVariant.Light };
        window.Show();
        try
        {
            var surface = Assert.IsType<Border>(toolbar.Content);
            Dispatcher.UIThread.RunJobs();
            var light = Assert.IsAssignableFrom<ISolidColorBrush>(surface.Background).Color;
            Assert.Equal(Assert.IsAssignableFrom<ISolidColorBrush>(window.Background).Color, light);

            window.RequestedThemeVariant = ThemeVariant.Dark;
            Dispatcher.UIThread.RunJobs();
            var dark = Assert.IsAssignableFrom<ISolidColorBrush>(surface.Background).Color;
            Assert.Equal(Assert.IsAssignableFrom<ISolidColorBrush>(window.Background).Color, dark);
            Assert.NotEqual(light, dark);
        }
        finally
        {
            window.Close();
        }
    }
}
