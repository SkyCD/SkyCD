using SkyCD.Presentation.UserInterfaceCommands.File;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Media;
using SkyCD.App.Icons;
using SkyCD.Documents;
using SkyCD.Presentation.ViewModels;
using Xunit;

namespace SkyCD.App.Tests;

[Collection("Icon artwork")]
public sealed class ToolbarIconsTests
{
    static ToolbarIconsTests()
    {
        var builder = AppBuilder.Configure<Application>()
            .UseStandardRuntimePlatformSubsystem()
            .UseSkia();
        builder.RuntimePlatformServicesInitializer?.Invoke();
        builder.RenderingSubsystemInitializer?.Invoke();
    }

    [Fact]
    public void EveryToolbarCommand_HasDistinctReusableArtwork()
    {
        using var vm = MainWindowViewModel.CreateForInMemoryCatalog(TestCatalogEntries.Default());
        var commands = vm.ToolbarCommands();

        Assert.Equal(vm.BuiltInFileToolbar.Buttons.Select(button => button.CommandId).Order(), commands.Select(command => command.Button.CommandId).Order());
        Assert.All(commands, command =>
        {
            Assert.NotNull(command.Button.Icon);
            Assert.NotEmpty(command.Button.Icon);
            Assert.NotNull(IconArtworkResolver.TryResolveImage(command.Button.Icon));
        });
        Assert.Equal(commands.Count, commands.Select(command => Convert.ToBase64String(command.Button.Icon!)).Distinct().Count());
        foreach (var command in vm.ToolbarCommands())
        {
            Assert.Same(commands.Single(previous => previous.Button.CommandId == command.Button.CommandId).Button.Icon, command.Button.Icon);
        }
    }

    [Fact]
    public void OptionsLists_ExposeTheCommandIconAndKeepSeparatorsPlain()
    {
        using var vm = MainWindowViewModel.CreateForInMemoryCatalog(TestCatalogEntries.Default());
        var commands = vm.ToolbarCommands();
        var dialog = new ToolbarCustomizationViewModel(
            vm.CreateToolbarChoices(vm.BuiltInFileToolbar, IconArtworkResolver.TryResolveImage), ToolbarLayout.CreateDefault());

        Assert.All(dialog.AvailableButtons, item =>
        {
            var command = commands.Single(command => command.Button.CommandId == item.Id);
            Assert.Same(IconArtworkResolver.TryResolveImage(command.Button.Icon), item.Icon);
            Assert.NotNull(item.Icon);
        });
        Assert.All(dialog.ConfiguredButtons.Where(item => !item.IsSeparator), item => Assert.NotNull(item.Icon));
        Assert.Null(Assert.Single(dialog.ConfiguredButtons, item => item.IsSeparator).Icon);
    }

    [Fact]
    public void Customization_ResolvesEachCommandIconThroughTheResolver()
    {
        using var vm = MainWindowViewModel.CreateForInMemoryCatalog(TestCatalogEntries.Default());
        var commands = vm.ToolbarCommands();
        var requested = new List<byte[]?>();
        var dialog = new ToolbarCustomizationViewModel(
            vm.CreateToolbarChoices(vm.BuiltInFileToolbar, artwork =>
            {
                requested.Add(artwork);
                return IconArtworkResolver.TryResolveImage(artwork);
            }), ToolbarLayout.CreateDefault());

        Assert.Equal(commands.Count, requested.Count);
        for (var index = 0; index < commands.Count; index++)
        {
            Assert.Same(commands[index].Button.Icon, requested[index]);
        }
        Assert.All(dialog.AvailableButtons, item => Assert.IsAssignableFrom<IImage>(item.Icon));
        Assert.Null(Assert.Single(dialog.ConfiguredButtons, item => item.IsSeparator).Icon);
    }

    [Fact]
    public void SavedLayout_ResolvesArtworkFromCommandIds()
    {
        var options = new AppOptionsDocument
        {
            ActiveToolbarId = MainWindowViewModel.FileToolbarId,
            Toolbar =
            [
                ToolbarItemDocument.Command(NewCatalogCommand.Id),
                ToolbarItemDocument.Command(OpenCatalogCommand.Id),
                ToolbarItemDocument.Command(SaveCatalogCommand.Id)
            ]
        };
        using var vm = MainWindowViewModel.CreateForInMemoryCatalog(TestCatalogEntries.Default());
        vm.LoadToolbarLayout(options.Toolbar, options.ActiveToolbarId, options.PluginToolbarLayouts,
            options.VisibleToolbarIds, options.TopToolbarIds, options.BottomToolbarIds, options.ToolbarPositions);

        Assert.Equal([NewCatalogCommand.Id, OpenCatalogCommand.Id, SaveCatalogCommand.Id],
            vm.ToolbarEntries.Select(entry => entry.CommandId));
        var commands = vm.ToolbarCommands().ToDictionary(command => command.Button.CommandId, StringComparer.Ordinal);
        Assert.All(vm.ToolbarEntries, entry =>
            Assert.NotNull(IconArtworkResolver.TryResolveImage(commands[entry.CommandId!].Button.Icon)));
    }

    [Fact]
    public void DesignTokens_IncludeTheSharedIconSlot()
    {
        // The toolbar template and both Options lists read the same slot instead of ad-hoc 16s.
        var tokens = File.ReadAllText(ComponentSource.PathFor("SkyCD.UI.Components", "Styles", "DesignTokens.axaml"));
        var styles = File.ReadAllText(ComponentSource.PathFor("SkyCD.UI.Components", "Styles", "ButtonStyles.axaml"));

        Assert.Contains("<x:Double x:Key=\"SkyIconSize\">16</x:Double>", tokens, StringComparison.Ordinal);
        Assert.Contains("Width=\"{DynamicResource SkyIconSize}\"", styles, StringComparison.Ordinal);
    }
}
