using System;
using System.Linq;
using System.Text;
using System.Xml.Linq;
using SkyCD.Lookup.Twemoji;
using SkyCD.Presentation.Icons;
using SkyCD.Presentation.ViewModels;
using Xunit;

namespace SkyCD.App.Tests;

public sealed class TwemojiToolbarIconTests
{
    [Theory]
    [InlineData(ToolbarCommandIds.NewCatalog, "📄")]
    [InlineData(ToolbarCommandIds.OpenCatalog, "📂")]
    [InlineData(ToolbarCommandIds.SaveCatalog, "💾")]
    [InlineData(ToolbarCommandIds.SaveCatalogAs, "📝")]
    [InlineData(ToolbarCommandIds.Undo, "↩️")]
    [InlineData(ToolbarCommandIds.Redo, "↪️")]
    [InlineData(ToolbarCommandIds.DeleteItem, "🗑️")]
    [InlineData(ToolbarCommandIds.Properties, "🪪")]
    [InlineData(ToolbarCommandIds.ViewTiles, "🖼️")]
    [InlineData(ToolbarCommandIds.ViewDetails, "🗂️")]
    [InlineData(ToolbarCommandIds.Refresh, "🔃")]
    [InlineData(ToolbarCommandIds.Find, "🔍")]
    [InlineData(ToolbarCommandIds.AdvancedFind, "🔭")]
    [InlineData(ToolbarCommandIds.Options, "⚙️")]
    public void ColoredToolbarCommand_UsesTheSameTwemojiArtwork(string commandId, string emoji)
    {
        using var vm = MainWindowViewModel.CreateForInMemoryCatalog(TestCatalogEntries.Default());
        var command = vm.ToolbarCommands().Single(command => command.Id == commandId);
        var icon = Assert.IsType<IconifyBundle.Icon>(TwemojiAssetCatalog.FindByEmoji(emoji));
        Assert.Same(IconArtworkBytes.Get(icon), command.Icon);
        var svg = XElement.Parse(Encoding.UTF8.GetString(command.Icon!));
        Assert.Contains(svg.Descendants(), element =>
            element.Attribute("fill") is { Value: var fill } && fill.StartsWith('#'));
    }

    [Theory]
    [InlineData(ToolbarCommandIds.AddItem)]
    [InlineData(ToolbarCommandIds.ViewSmallIcons)]
    [InlineData(ToolbarCommandIds.ViewLargeIcons)]
    [InlineData(ToolbarCommandIds.ViewList)]
    [InlineData(ToolbarCommandIds.StatusBar)]
    public void MonochromeToolbarCommand_UsesTheThemeColor(string commandId)
    {
        using var vm = MainWindowViewModel.CreateForInMemoryCatalog(TestCatalogEntries.Default());
        var command = vm.ToolbarCommands().Single(command => command.Id == commandId);
        var svg = XElement.Parse(Encoding.UTF8.GetString(command.Icon!));
        var path = Assert.Single(svg.Elements());
        Assert.Equal("currentColor", (string?)path.Attribute("fill"));
        Assert.Equal("0 0 16 16", (string?)svg.Attribute("viewBox"));
    }
}
