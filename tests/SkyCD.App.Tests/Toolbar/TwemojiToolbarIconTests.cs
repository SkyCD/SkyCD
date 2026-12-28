using SkyCD.Presentation.UserInterfaceCommands.View;
using SkyCD.Presentation.UserInterfaceCommands.Tools;
using SkyCD.Presentation.UserInterfaceCommands.File;
using SkyCD.Presentation.UserInterfaceCommands.Edit;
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
    [InlineData(NewCatalogCommand.Id, "📄")]
    [InlineData(OpenCatalogCommand.Id, "📂")]
    [InlineData(SaveCatalogCommand.Id, "💾")]
    [InlineData(SaveCatalogAsCommand.Id, "📝")]
    [InlineData(UndoCommand.Id, "↩️")]
    [InlineData(RedoCommand.Id, "↪️")]
    [InlineData(DeleteCatalogItemsCommand.Id, "🗑️")]
    [InlineData(ShowItemPropertiesCommand.Id, "🪪")]
    [InlineData(ShowTilesCommand.Id, "🖼️")]
    [InlineData(ShowDetailsViewCommand.Id, "🗂️")]
    [InlineData(RefreshCatalogCommand.Id, "🔃")]
    [InlineData(FindCatalogItemsCommand.Id, "🔍")]
    [InlineData(OpenOptionsCommand.Id, "⚙️")]
    [InlineData(AddCatalogItemCommand.Id, "🆕")]
    [InlineData(ShowSmallIconsCommand.Id, "🔹")]
    [InlineData(ShowLargeIconsCommand.Id, "🔷")]
    [InlineData(ShowListViewCommand.Id, "📋")]
    [InlineData(ToggleStatusBarCommand.Id, "ℹ️")]
    public void ColoredToolbarCommand_UsesTheSameTwemojiArtwork(string commandId, string emoji)
    {
        using var vm = MainWindowViewModel.CreateForInMemoryCatalog(TestCatalogEntries.Default());
        var command = vm.ToolbarCommands().Single(command => command.Button.CommandId == commandId);
        var icon = Assert.IsType<IconifyBundle.Icon>(TwemojiAssetCatalog.FindByEmoji(emoji));
        Assert.Same(IconArtworkBytes.Get(icon), command.Button.Icon);
        var svg = XElement.Parse(Encoding.UTF8.GetString(command.Button.Icon!));
        Assert.Contains(svg.Descendants(), element =>
            element.Attribute("fill") is { Value: var fill } && fill.StartsWith('#'));
    }
}
