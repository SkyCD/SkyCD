using System.IO;
using System.Linq;
using System.Xml.Linq;
using Avalonia;
using Avalonia.Media;
using SkyCD.Lookup.Twemoji.Avalonia;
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
        var svg = XDocument.Load(Path.Combine(assets, name + ".svg")).Root!;
        var image = ArtworkRenderer.CreateDrawing(svg, 36, 36, name);
        var drawing = Assert.IsType<DrawingGroup>(image.Drawing);
        return drawing.Children.Skip(1)
            .Select(layer => Assert.IsAssignableFrom<ISolidColorBrush>(Assert.IsType<GeometryDrawing>(layer).Brush).Color)
            .ToArray();
    }
}
