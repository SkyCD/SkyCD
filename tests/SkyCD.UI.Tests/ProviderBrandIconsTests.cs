using System.Linq;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using SkyCD.UI.Icons;
using Xunit;

namespace SkyCD.UI.Tests;

/// <summary>
/// Issue #2420: provider brand artwork comes from the offline SkyCD.Resource.Icons.Lobe package and
/// renders as brand-colored geometry, while an unknown or unreadable asset leaves the caller's
/// neutral glyph in place.
/// </summary>
public sealed class ProviderBrandIconsTests
{
    [AvaloniaTheory]
    [InlineData("googlecloud")]
    [InlineData("deepl")]
    [InlineData("microsoft")]
    public void KnownBrandsRenderBrandColoredGeometry(string brand)
    {
        var drawing = ProviderBrandIcons.TryCreate(brand);

        var group = Assert.IsAssignableFrom<DrawingGroup>(drawing?.Drawing);
        var layers = group.Children.OfType<GeometryDrawing>().Skip(1).ToArray();
        Assert.NotEmpty(layers);
        Assert.All(layers, layer => Assert.IsType<SolidColorBrush>(layer.Brush));
    }

    [AvaloniaFact]
    public void EveryMappedBrandRenders()
    {
        Assert.NotEmpty(ProviderBrandIcons.KnownBrands);
        Assert.All(ProviderBrandIcons.KnownBrands, brand => Assert.NotNull(ProviderBrandIcons.TryCreate(brand)));
    }

    [AvaloniaTheory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("unknown-provider")]
    public void UnknownBrandsHaveNoArtwork(string? brand)
    {
        Assert.Null(ProviderBrandIcons.TryCreate(brand));
    }

    [AvaloniaFact]
    public void BrandLookupIgnoresCase()
    {
        Assert.NotNull(ProviderBrandIcons.TryCreate("DeepL"));
    }
}
