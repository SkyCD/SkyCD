using System;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using SkyCD.UI.Controls.Toolbars;
using CommunityToolkit.Mvvm.Input;
using Avalonia.Media;
using Avalonia.Styling;
using SkyCD.App.Icons;
using SkyCD.Presentation.ViewModels;
using Xunit;

namespace SkyCD.UI.Tests;

/// <summary>
/// Toolbar artwork is shared between the toolbar and customization dialog, including theme-colored SVG.
/// </summary>
public sealed class ToolbarIconFallbackTests
{
    [AvaloniaFact]
    public void PluginArtwork_RendersInToolbarAndCustomization()
    {
        var artwork = "<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 16 16\"><circle cx=\"8\" cy=\"8\" r=\"6\"/></svg>"u8.ToArray();
        var descriptor = new ToolbarCommandDescriptor
        {
            Id = "demo.action",
            Category = "Demo",
            Label = "Manage lending history",
            Icon = artwork,
            Command = new RelayCommand(() => { })
        };
        var image = Assert.IsAssignableFrom<IImage>(IconArtworkResolver.TryResolveImage(artwork));
        var editor = new ToolbarCustomizationViewModel([descriptor], [],
            iconResolver: IconArtworkResolver.TryResolveImage);
        Assert.Same(image, Assert.Single(editor.AvailableButtons).Icon);

        var button = new ClassicToolbarButton { Text = descriptor.Label, ImageSrc = image, Command = descriptor.Command };
        var toolbar = new ClassicToolbar();
        toolbar.Items.Add(button);
        var window = new Window { Width = 320, Height = 100, Content = toolbar };
        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            Assert.True(button.Bounds.Width > 0);
            Assert.True(button.Bounds.Width <= window.Width, $"Button bounds: {button.Bounds}; window width: {window.Width}");
            using var bitmap = new RenderTargetBitmap(new PixelSize(320, 25), new Vector(96, 96));
            bitmap.Render(toolbar);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaTheory]
    [InlineData(ToolbarCommandIds.AddItem)]
    [InlineData(ToolbarCommandIds.ViewSmallIcons)]
    [InlineData(ToolbarCommandIds.ViewLargeIcons)]
    [InlineData(ToolbarCommandIds.ViewList)]
    [InlineData(ToolbarCommandIds.StatusBar)]
    public void MonochromeArtwork_UsesTheActiveThemeForeground(string commandId)
    {
        using var viewModel = MainWindowViewModel.CreateForInMemoryCatalog([]);
        var command = viewModel.ToolbarCommands().Single(command => command.Id == commandId);
        var application = Application.Current!;
        var originalTheme = application.RequestedThemeVariant;
        try
        {
            application.RequestedThemeVariant = ThemeVariant.Light;
            var light = Assert.IsType<DrawingImage>(IconArtworkResolver.TryResolveImage(command.Icon));
            var lightColor = Assert.IsAssignableFrom<ISolidColorBrush>(Assert.IsType<GeometryDrawing>(
                Assert.IsType<DrawingGroup>(light.Drawing).Children.Last()).Brush).Color;
            application.RequestedThemeVariant = ThemeVariant.Dark;
            var dark = Assert.IsType<DrawingImage>(IconArtworkResolver.TryResolveImage(command.Icon));
            var darkColor = Assert.IsAssignableFrom<ISolidColorBrush>(Assert.IsType<GeometryDrawing>(
                Assert.IsType<DrawingGroup>(dark.Drawing).Children.Last()).Brush).Color;
            Assert.NotEqual(lightColor, darkColor);
            Assert.Same(dark, IconArtworkResolver.TryResolveImage(command.Icon));
        }
        finally
        {
            application.RequestedThemeVariant = originalTheme;
        }
    }
}
