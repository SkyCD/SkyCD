using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Media;
using SkyCD.Imaging;
using Xunit;

namespace SkyCD.App.Tests;

internal static class TwemojiArtworkTestAssets
{
    static TwemojiArtworkTestAssets()
    {
        var builder = AppBuilder.Configure<Application>()
            .UseStandardRuntimePlatformSubsystem()
            .UseSkia();
        builder.RuntimePlatformServicesInitializer?.Invoke();
        builder.RenderingSubsystemInitializer?.Invoke();
    }

    internal static Color[] ReadColors(string assets, string name)
    {
        using var svg = File.OpenRead(Path.Combine(assets, name + ".svg"));
        var image = Assert.IsType<DrawingImage>(ArtworkRenderer.LoadSvg(svg));
        var drawing = Assert.IsType<DrawingGroup>(image.Drawing);
        return drawing.Children.Skip(1)
            .Select(layer => Assert.IsAssignableFrom<ISolidColorBrush>(Assert.IsType<GeometryDrawing>(layer).Brush).Color)
            .ToArray();
    }
}
