using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using SkyCD.UI.Controls.Toolbars;
using CommunityToolkit.Mvvm.Input;
using Avalonia.Media;
using SkyCD.App.Icons;
using SkyCD.Presentation.ViewModels;
using Xunit;

namespace SkyCD.UI.Tests;

/// <summary>
/// Issue #1140: commands without a fitting emoji keep their project-owned monochrome glyphs.
/// Resolving them paints a real drawing through the fallback branch, which also proves the
/// glyph dictionary entries parse.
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
        var image = Assert.IsAssignableFrom<IImage>(ToolbarIconResolver.ResolvePluginArtwork(artwork));
        var editor = new ToolbarCustomizationViewModel([descriptor], [],
            iconResolver: ToolbarIconResolver.Resolve, pluginIconResolver: ToolbarIconResolver.ResolvePluginArtwork);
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
    [InlineData(ToolbarIconKeys.AddItem)]
    [InlineData(ToolbarIconKeys.ViewSmallIcons)]
    [InlineData(ToolbarIconKeys.ViewLargeIcons)]
    [InlineData(ToolbarIconKeys.ViewList)]
    [InlineData(ToolbarIconKeys.StatusBar)]
    [InlineData(ToolbarIconKeys.Options)]
    public void UnmappedCommands_FallBackToTheirMonochromeGlyphs(string key)
    {
        var image = ToolbarIconResolver.Resolve(key);

        var drawing = Assert.IsAssignableFrom<DrawingImage>(image);
        var group = Assert.IsAssignableFrom<DrawingGroup>(drawing.Drawing);
        Assert.NotEmpty(group.Children);
    }
}
