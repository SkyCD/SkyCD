using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Avalonia;
using Avalonia.Media;
using SkyCD.App.Icons;
using SkyCD.Presentation.ViewModels;
using Xunit;

namespace SkyCD.App.Tests;

/// <summary>
/// Issue #1022: every shipped toolbar command paints colored Twemoji artwork through the solid-fill pipeline
/// the language flags use, and a key with no emoji equivalent keeps its monochrome glyph.
/// </summary>
public sealed class TwemojiToolbarIconTests : IDisposable
{
    public TwemojiToolbarIconTests() => ClearSeams();

    public void Dispose() => ClearSeams();

    private static void ClearSeams()
    {
        TwemojiToolbarIcons.LoaderOverride = null;
        ToolbarIconResolver.ArtworkLoaderOverride = null;
        ToolbarIconResolver.GlyphLoaderOverride = null;
        ToolbarIconResolver.AssetLoaderOverride = null;
    }

    /// <summary>
    /// Issue #1140: only commands with a fitting emoji keep colored artwork; the view modes, the list,
    /// the status bar and the add command fall back to their project-owned monochrome glyphs, which
    /// read without a label on both themes. Issue #1187 moved the options page into the colored set
    /// with the gear, leaving properties the ID card.
    /// </summary>
    [Fact]
    public void ColoredArtwork_CoversExactlyTheCommandsWithAFittingEmoji()
    {
        var expected = new[]
        {
            ToolbarIconKeys.NewCatalog,
            ToolbarIconKeys.OpenCatalog,
            ToolbarIconKeys.SaveCatalog,
            ToolbarIconKeys.SaveCatalogAs,
            ToolbarIconKeys.Undo,
            ToolbarIconKeys.Redo,
            ToolbarIconKeys.DeleteItem,
            ToolbarIconKeys.Properties,
            ToolbarIconKeys.ViewTiles,
            ToolbarIconKeys.ViewDetails,
            ToolbarIconKeys.Refresh,
            ToolbarIconKeys.Find,
            ToolbarIconKeys.AdvancedFind,
            ToolbarIconKeys.Options,
            ToolbarIconKeys.Tags,
            ToolbarIconKeys.Collections,
            ToolbarIconKeys.SaveSearchAsCollection,
        };

        Assert.Equal(expected.Order(StringComparer.Ordinal), TwemojiToolbarIcons.Keys.Order(StringComparer.Ordinal));

        foreach (var key in new[]
                 {
                     ToolbarIconKeys.AddItem,
                     ToolbarIconKeys.ViewSmallIcons,
                     ToolbarIconKeys.ViewLargeIcons,
                     ToolbarIconKeys.ViewList,
                     ToolbarIconKeys.StatusBar,
                 })
        {
            Assert.DoesNotContain(key, TwemojiToolbarIcons.Keys);
        }
    }

    [Fact]
    public void ColoredArtwork_MapsNoUnknownKey()
    {
        var shipped = new HashSet<string>(ShippedToolbarKeys(), StringComparer.Ordinal);

        var extra = TwemojiToolbarIcons.Keys.Where(key => !shipped.Contains(key)).ToArray();

        Assert.Empty(extra);
    }

    /// <summary>
    /// Issue #1140: the hook arrowheads were verified against the shipped SVG geometry —
    /// RightArrowCurvingLeft draws ↩ (undo) and LeftArrowCurvingRight draws ↪ (redo).
    /// Issue #1187: the options page gets the gear while properties paints the ID card, so the
    /// two commands no longer share one metaphor.
    /// </summary>
    [Fact]
    public void CorrectedCommands_PaintSemanticallyFittingArtwork()
    {
        Assert.Equal("right-arrow-curving-left", TwemojiToolbarIcons.IconNameFor(ToolbarIconKeys.Undo));
        Assert.Equal("left-arrow-curving-right", TwemojiToolbarIcons.IconNameFor(ToolbarIconKeys.Redo));
        Assert.Equal("gear", TwemojiToolbarIcons.IconNameFor(ToolbarIconKeys.Options));
        Assert.Equal("identification-card", TwemojiToolbarIcons.IconNameFor(ToolbarIconKeys.Properties));
    }

    /// <summary>
    /// The asset the running application loads, parsed through the shared pipeline: a mapped icon must be
    /// flat solid-filled artwork, or the toolbar would fail while rebuilding. A name that did not match the
    /// Twemoji member it stands for would not have been materialized, so the missing file fails here.
    /// </summary>
    [Fact]
    public void EveryMappedIcon_ShipsSolidFilledArtworkWithItsOwnColors()
    {
        var assets = ToolbarAssetDirectory();
        var materialized = Directory.EnumerateFiles(assets, "*.svg")
            .Select(Path.GetFileNameWithoutExtension)
            .ToHashSet(StringComparer.Ordinal);

        foreach (var key in TwemojiToolbarIcons.Keys)
        {
            var name = TwemojiToolbarIcons.IconNameFor(key);

            Assert.True(materialized.Contains(name), $"Twemoji asset '{name}' for '{key}' was not materialized in {assets}.");

            var colors = TwemojiArtworkTestAssets.ReadColors(assets, name);

            Assert.NotEmpty(colors);
            Assert.All(colors, color => Assert.True(color.A > 0, $"Layer fill '{color}' paints nothing."));
        }
    }

    [Fact]
    public void ToolbarArtwork_PaintsWithTheEmojiPaletteNotOneFlatColor()
    {
        var assets = ToolbarAssetDirectory();

        var fills = TwemojiToolbarIcons.Keys
            .SelectMany(key => TwemojiArtworkTestAssets.ReadColors(assets, TwemojiToolbarIcons.IconNameFor(key)))
            .Distinct()
            .ToArray();

        Assert.True(
            fills.Length >= 10,
            $"The toolbar artwork is expected to be colorful, but paints only {fills.Length} distinct colors.");
    }

    [Fact]
    public void MappedIcons_AreDistinctArtwork()
    {
        var names = TwemojiToolbarIcons.Keys.Select(TwemojiToolbarIcons.IconNameFor).ToArray();

        Assert.Equal(names.Length, names.Distinct(StringComparer.Ordinal).Count());
    }

    /// <summary>
    /// Issue #1059: New paints a document like Open, Save and Find paint their objects; the colored
    /// "NEW" word badge read as a stray bitmap among the toolbar's object metaphors.
    /// </summary>
    [Fact]
    public void NewCatalog_UsesTheDocumentArtworkInsteadOfTheNewWordBadge()
    {
        Assert.Equal("page-facing-up", TwemojiToolbarIcons.IconNameFor(ToolbarIconKeys.NewCatalog));
    }

    [Fact]
    public void Resolver_PrefersColoredArtworkOverTheThemePaintedGlyph()
    {
        var colored = new StubImage();
        var glyphRequests = new List<string>();
        ToolbarIconResolver.ArtworkLoaderOverride = _ => colored;
        ToolbarIconResolver.GlyphLoaderOverride = key =>
        {
            glyphRequests.Add(key);
            return new StubImage();
        };

        var image = ToolbarIconResolver.Resolve(ToolbarIconKeys.Undo);

        Assert.Same(colored, image);
        Assert.Empty(glyphRequests);
    }

    [Fact]
    public void Resolver_FallsBackToTheMonochromeGlyphForAnUnmappedKey()
    {
        var glyph = new StubImage();
        var artworkRequests = new List<string>();
        var glyphRequests = new List<string>();
        ToolbarIconResolver.ArtworkLoaderOverride = key =>
        {
            artworkRequests.Add(key);
            return null;
        };
        ToolbarIconResolver.GlyphLoaderOverride = key =>
        {
            glyphRequests.Add(key);
            return glyph;
        };

        var image = ToolbarIconResolver.Resolve("ToolbarIcon.PluginCustom");

        Assert.Same(glyph, image);
        Assert.Equal(["ToolbarIcon.PluginCustom"], artworkRequests);
        Assert.Equal(["ToolbarIcon.PluginCustom"], glyphRequests);
    }

    private static IEnumerable<string> ShippedToolbarKeys() =>
        typeof(ToolbarIconKeys)
            .GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(field => field.IsLiteral && field.FieldType == typeof(string))
            .Select(field => (string)field.GetRawConstantValue()!);

    private sealed class StubImage : IImage
    {
        public Size Size => new(16, 16);

        public void Draw(DrawingContext context, Rect sourceRect, Rect destRect)
        {
        }
    }

    private static string ToolbarAssetDirectory()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null
            && !directory.Name.Equals("Debug", StringComparison.OrdinalIgnoreCase)
            && !directory.Name.Equals("Release", StringComparison.OrdinalIgnoreCase))
        {
            directory = directory.Parent;
        }

        var configuration = directory?.Name
            ?? throw new InvalidOperationException($"The test output {AppContext.BaseDirectory} is not under a Debug or Release build folder.");
        var assets = Path.Combine(
            FindRepoRoot(), "src", "SkyCD.App", "bin", configuration, "net10.0", "iconifybundle", "twemoji");

        Assert.True(Directory.Exists(assets), $"The Twemoji asset directory {assets} was not built.");
        return assets;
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
