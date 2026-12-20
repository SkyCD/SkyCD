using System;
using System.Globalization;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Media;

using SkyCD.App.Icons;
using SkyCD.Documents;
using SkyCD.Presentation.ViewModels;
using Xunit;

namespace SkyCD.App.Tests;

/// <summary>
/// Issue #933: every toolbar command carries a vector icon, the toolbar and the Options lists resolve it
/// through one source, and no command silently falls back to a text-only button. Issue #1022 keeps that
/// contract while the artwork itself became colored Twemoji, so the glyph dictionary is the fallback.
/// </summary>
[Collection("Icon artwork")]
public sealed class ToolbarIconsTests : IDisposable
{
    // Geometry parsing needs the render platform: without it ArtworkRenderer falls back to
    // SvgImage and that fallback stays in the shared cache, which later DrawingImage asserts
    // would then fail depending on which test ran first.
    static ToolbarIconsTests()
    {
        var builder = AppBuilder.Configure<Application>()
            .UseStandardRuntimePlatformSubsystem()
            .UseSkia();
        builder.RuntimePlatformServicesInitializer?.Invoke();
        builder.RenderingSubsystemInitializer?.Invoke();
    }
    private static readonly string GlyphDictionaryFile =
        Path.Combine(FindRepoRoot(), "src", "SkyCD.App", "Styles", "ToolbarIcons.axaml");

    public ToolbarIconsTests()
    {
        ToolbarIconResolver.ArtworkLoaderOverride = null;
        ToolbarIconResolver.GlyphLoaderOverride = null;
    }

    public void Dispose()
    {
        ToolbarIconResolver.ArtworkLoaderOverride = null;
        ToolbarIconResolver.GlyphLoaderOverride = null;
    }

    [Fact]
    public void EveryToolbarCommand_HasANonEmptyIcon()
    {
        using var vm = MainWindowViewModel.CreateForInMemoryCatalog(TestCatalogEntries.Default());

        var commands = vm.ToolbarCommands();

        Assert.Equal(ToolbarCommandIds.All.Order(), commands.Select(command => command.Id).Order());
        Assert.All(commands, command =>
        {
            Assert.False(string.IsNullOrWhiteSpace(command.IconPath), $"Toolbar command '{command.Id}' has no icon.");
            Assert.StartsWith("ToolbarIcon.", command.IconPath, StringComparison.Ordinal);
        });
    }

    [Fact]
    public void EveryToolbarCommand_IconIsDefinedInTheGlyphDictionary()
    {
        using var vm = MainWindowViewModel.CreateForInMemoryCatalog(TestCatalogEntries.Default());
        var glyphKeys = ReadGlyphDictionary();

        var missing = vm.ToolbarCommands()
            .Where(command => command.IconPath is null || !glyphKeys.ContainsKey(command.IconPath))
            .Select(command => command.Id)
            .ToArray();

        Assert.Empty(missing);
        Assert.Equal(ToolbarCommandIds.All.Count, vm.ToolbarCommands().Select(command => command.IconPath).Distinct().Count());
    }

    [Fact]
    public void GlyphDictionary_ShipsOneCrispGlyphPerCommandWithoutAdsOrDuplicates()
    {
        var glyphs = ReadGlyphDictionary();

        Assert.Equal(ToolbarCommandIds.All.Count + 3, glyphs.Count);
        Assert.Contains(ToolbarIconKeys.Tags, glyphs.Keys);
        Assert.Contains(ToolbarIconKeys.Collections, glyphs.Keys);
        Assert.Contains(ToolbarIconKeys.SaveSearchAsCollection, glyphs.Keys);
        Assert.Equal(glyphs.Count, glyphs.Values.Distinct(StringComparer.Ordinal).Count());
        foreach (var (key, path) in glyphs)
        {
            var numbers = System.Text.RegularExpressions.Regex
                .Matches(path, @"-?\d+(?:\.\d+)?")
                .Select(match => double.Parse(match.Value, CultureInfo.InvariantCulture))
                .ToArray();

            // Every coordinate stays on the 16px slot: no negative leads and nothing past the right/bottom edge.
            Assert.NotEmpty(numbers);
            Assert.All(numbers, value => Assert.InRange(value, 0, GlyphSize));
        }
    }

    [Fact]
    public void OptionsLists_ExposeTheCommandIconAndKeepSeparatorsPlain()
    {
        ToolbarIconResolver.ArtworkLoaderOverride = _ => CreateGlyphImage();
        using var vm = MainWindowViewModel.CreateForInMemoryCatalog(TestCatalogEntries.Default());
        var dialog = new ToolbarCustomizationViewModel(
            vm.ToolbarCommands(),
            ToolbarLayout.CreateDefault(),
            iconResolver: ToolbarIconResolver.Resolve);

        Assert.All(dialog.AvailableButtons, item => Assert.NotNull(item.Icon));
        Assert.All(
            dialog.ConfiguredButtons.Where(item => !item.IsSeparator),
            item => Assert.NotNull(item.Icon));
        Assert.Null(Assert.Single(dialog.ConfiguredButtons, item => item.IsSeparator).Icon);
    }

    [Fact]
    public void Customization_ResolvesEachCommandIconThroughTheResolver()
    {
        using var vm = MainWindowViewModel.CreateForInMemoryCatalog(TestCatalogEntries.Default());
        var commands = vm.ToolbarCommands();
        var requested = new System.Collections.Generic.List<string?>();
        var dialog = new ToolbarCustomizationViewModel(
            commands,
            ToolbarLayout.CreateDefault(),
            iconResolver: key =>
            {
                requested.Add(key);
                return CreateGlyphImage();
            });

        Assert.Equal(commands.Select(command => command.IconPath), requested);
        Assert.All(dialog.AvailableButtons, item => Assert.IsAssignableFrom<IImage>(item.Icon));
        Assert.All(
            dialog.ConfiguredButtons.Where(item => !item.IsSeparator),
            item => Assert.IsAssignableFrom<IImage>(item.Icon));
        Assert.Null(Assert.Single(dialog.ConfiguredButtons, item => item.IsSeparator).Icon);
    }

    [Theory]
    [InlineData("/Assets/new.png", ToolbarIconKeys.NewCatalog)]
    [InlineData("/Assets/open.png", ToolbarIconKeys.OpenCatalog)]
    [InlineData("/Assets/save.png", ToolbarIconKeys.SaveCatalog)]
    [InlineData("  /Assets/open.png  ", ToolbarIconKeys.OpenCatalog)]
    [InlineData("ToolbarIcon.Undo", ToolbarIconKeys.Undo)]
    [InlineData("/Assets/plugin-custom.png", "/Assets/plugin-custom.png")]
    public void ToolbarIconKeys_MigrateLegacyAssetReferences(string reference, string expected)
    {
        Assert.Equal(expected, ToolbarIconKeys.MigrateLegacyIconReference(reference));
    }

    [Fact]
    public void ToolbarIconKeys_LeaveEmptyReferencesEmpty()
    {
        Assert.Null(ToolbarIconKeys.MigrateLegacyIconReference(null));
        Assert.Equal(string.Empty, ToolbarIconKeys.MigrateLegacyIconReference(string.Empty));
    }

    [Fact]
    public void SavedLayout_RendersThroughCanonicalIconKeys()
    {
        // Issue #3148: a saved layout only stores command ids, so loading it resolves the canonical
        // ToolbarIcon.* keys without needing a deleted-asset alias table in the icon resolver.
        var options = new AppOptionsDocument
        {
            ActiveToolbarId = MainWindowViewModel.FileToolbarId,
            Toolbar =
            [
                ToolbarItemDocument.Command(ToolbarCommandIds.NewCatalog),
                ToolbarItemDocument.Command(ToolbarCommandIds.OpenCatalog),
                ToolbarItemDocument.Command(ToolbarCommandIds.SaveCatalog)
            ]
        };
        using var vm = MainWindowViewModel.CreateForInMemoryCatalog(TestCatalogEntries.Default());
        vm.LoadToolbarLayout(options.Toolbar, options.ActiveToolbarId, options.PluginToolbarLayouts,
            options.VisibleToolbarIds, options.TopToolbarIds, options.BottomToolbarIds, options.ToolbarPositions);

        Assert.Equal(
            [ToolbarCommandIds.NewCatalog, ToolbarCommandIds.OpenCatalog, ToolbarCommandIds.SaveCatalog],
            vm.ToolbarEntries.Select(entry => entry.CommandId));
        var commands = vm.ToolbarCommands().ToDictionary(command => command.Id, StringComparer.Ordinal);
        Assert.All(vm.ToolbarEntries, entry =>
        {
            var iconPath = commands[entry.CommandId!].IconPath;
            Assert.StartsWith(ToolbarIconResolver.GlyphKeyPrefix, iconPath, StringComparison.Ordinal);
            Assert.NotNull(ToolbarIconResolver.Resolve(iconPath));
        });
    }

    [Theory]
    [InlineData("/Assets/add-from-media.png")]
    [InlineData("/Assets/add-from-folder.png")]
    [InlineData("/Assets/add-from-internet.png")]
    [InlineData("/Assets/capture-camera.png")]
    [InlineData("/Assets/new.png")]
    [InlineData("/Assets/open.png")]
    [InlineData("/Assets/save.png")]
    [InlineData("/Assets/network-folder.ico")]
    public void Resolver_RejectsDeletedLegacyAssetPaths(string asset)
    {
        // Issue #3148: deleted raster aliases are migrated before reaching the resolver; the resolver
        // has no alias table and fails loudly for a stale asset reference.
        Assert.Throws<InvalidOperationException>(() => ToolbarIconResolver.Resolve(asset));
    }

    [Fact]
    public void Resolver_FailsLoudlyForAnUnknownIcon()
    {
        ToolbarIconResolver.GlyphLoaderOverride = _ => null;

        var exception = Assert.Throws<InvalidOperationException>(() => ToolbarIconResolver.Resolve("ToolbarIcon.Missing"));

        Assert.Contains("ToolbarIcon.Missing", exception.Message, StringComparison.Ordinal);
        Assert.Contains(ToolbarIconResolver.GlyphDictionaryPath, exception.Message, StringComparison.Ordinal);
        Assert.Throws<InvalidOperationException>(() => ToolbarIconResolver.Resolve("Assets/not-a-path"));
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

    private const double GlyphSize = 16;

    private static System.Collections.Generic.Dictionary<string, string> ReadGlyphDictionary()
    {
        var document = System.Xml.Linq.XDocument.Load(GlyphDictionaryFile);
        System.Xml.Linq.XNamespace xaml = "http://schemas.microsoft.com/winfx/2006/xaml";

        return document.Descendants()
            .Where(element => element.Name.LocalName == "StreamGeometry")
            .ToDictionary(
                element => (string)element.Attribute(xaml + "Key")!,
                element => element.Value.Trim(),
                StringComparer.Ordinal);
    }

    private static IImage CreateGlyphImage() => new StubImage();

    private sealed class StubImage : IImage
    {
        public Size Size => new(GlyphSize, GlyphSize);

        public void Draw(DrawingContext context, Rect sourceRect, Rect destRect)
        {
        }
    }

    private static string FindRepoRoot()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current is not null)
        {
            if (File.Exists(Path.Combine(current.FullName, "SkyCD.slnx")))
            {
                return current.FullName;
            }

            current = current.Parent;
        }

        throw new DirectoryNotFoundException("Repository root with SkyCD.slnx was not found.");
    }
}
