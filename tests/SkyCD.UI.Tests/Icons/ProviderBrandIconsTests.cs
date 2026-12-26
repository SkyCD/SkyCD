using System;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Styling;
using SkyCD.UI.Icons;
using SkyCD.UI.Controls.RichText;
using SkyCD.UI.Localization;
using Xunit;

namespace SkyCD.UI.Tests;

/// <summary>
/// Issue #2420: provider brand artwork comes from the offline SkyCD.Resource.Icons.Lobe package and
/// renders as brand-colored geometry, while an unknown or unreadable asset leaves the caller's
/// neutral glyph in place.
/// </summary>
public sealed class ProviderBrandIconsTests
{
    [Fact]
    public void EveryForwardedTypeResolvesThroughTheHostUiAssembly()
    {
        var hostAssembly = typeof(ProviderBrandIcon).Assembly;
        var forwarded = hostAssembly.GetForwardedTypes().ToArray();

        Assert.NotEmpty(forwarded);
        Assert.All(forwarded, type => Assert.Same(
            type, Type.GetType($"{type.FullName}, {hostAssembly.GetName().Name}")));
    }

    [Fact]
    public void ProviderArtworkStaysInTheHostUiAssembly()
    {
        var hostAssembly = typeof(ProviderBrandIcon).Assembly;
        var componentsAssembly = typeof(RichTextEditor).Assembly;

        Assert.Null(componentsAssembly.GetType(typeof(ProviderBrandIcon).FullName!));
        Assert.Contains(typeof(LocalizationService), hostAssembly.GetForwardedTypes());
    }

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

    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("   ", false)]
    [InlineData("unknown-provider", false)]
    [InlineData("deepl", true)]
    [InlineData("DeepL", true)]
    [InlineData("  microsoft  ", true)]
    public void IsKnown_ReflectsTheMappedBrands(string? brand, bool expected) =>
        Assert.Equal(expected, ProviderBrandIcons.IsKnown(brand));

    [AvaloniaFact]
    public void DarkThemeTintsBrandsThatLoseContrast()
    {
        var light = ProviderBrandIcons.TryCreate("deepl");
        var dark = ProviderBrandIcons.TryCreate("deepl", darkTheme: true);

        Assert.NotNull(dark);
        Assert.NotSame(light, dark);
        var layers = Assert.IsAssignableFrom<DrawingGroup>(dark!.Drawing)
            .Children.OfType<GeometryDrawing>().Skip(1).ToArray();
        Assert.NotEmpty(layers);
        Assert.All(layers, layer =>
        {
            var color = Assert.IsType<SolidColorBrush>(layer.Brush).Color;
            Assert.True(color.R > 0x80 && color.G > 0x80 && color.B > 0x80,
                $"Expected a light monochrome tint, got {color}.");
        });
    }

    [AvaloniaFact]
    public void DarkThemeKeepsBrandsThatRead()
    {
        Assert.Same(ProviderBrandIcons.TryCreate("googlecloud"),
            ProviderBrandIcons.TryCreate("googlecloud", darkTheme: true));
        Assert.Same(ProviderBrandIcons.TryCreate("microsoft"),
            ProviderBrandIcons.TryCreate("microsoft", darkTheme: true));
    }

    [AvaloniaFact]
    public void IconFollowsThemeChanges()
    {
        var icon = new ProviderBrandIcon { Brand = "deepl" };
        var scope = new ThemeVariantScope { RequestedThemeVariant = ThemeVariant.Light, Child = icon };
        var window = new Window { Content = scope };
        window.Show();
        var light = icon.Source;
        Assert.NotNull(light);

        scope.RequestedThemeVariant = ThemeVariant.Dark;
        Assert.NotSame(light, icon.Source);

        window.Close();
    }
}
