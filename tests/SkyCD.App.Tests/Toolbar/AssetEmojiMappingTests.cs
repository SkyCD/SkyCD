using System;
using System.IO;
using System.Linq;
using Avalonia.Media;
using SkyCD.App.Converters;
using SkyCD.App.Icons;
using SkyCD.Lookup.Twemoji;
using Xunit;

namespace SkyCD.App.Tests;

/// <summary>
/// Issue #3129: every legacy raster image in <c>Assets/</c> has a real-emoji variant resolved through the
/// shared Twemoji lookup, so no runtime code path loads a packaged bitmap anymore.
/// </summary>
[Collection("Icon artwork")]
public sealed class AssetEmojiMappingTests : IDisposable
{
    private static readonly (string Asset, string Emoji, string Artwork)[] ExpectedMappings =
    [
        ("/Assets/add-from-media.png", "💿", "optical-disk"),
        ("/Assets/add-from-folder.png", "📁", "file-folder"),
        ("/Assets/add-from-internet.png", "🌍", "globe-showing-europe-africa"),
        ("/Assets/capture-camera.png", "📹", "video-camera"),
        ("/Assets/new.png", "📄", "page-facing-up"),
        ("/Assets/open.png", "📂", "open-file-folder"),
        ("/Assets/save.png", "💾", "floppy-disk"),
        ("/Assets/network-folder.ico", "🗃", "card-file-box"),
    ];

    public AssetEmojiMappingTests()
    {
        CatalogIconConverter.ClearCache();
        ToolbarIconResolver.ArtworkLoaderOverride = null;
        ToolbarIconResolver.GlyphLoaderOverride = null;
        ToolbarIconResolver.AssetLoaderOverride = null;
    }

    public void Dispose()
    {
        CatalogIconConverter.ClearCache();
        ToolbarIconResolver.ArtworkLoaderOverride = null;
        ToolbarIconResolver.GlyphLoaderOverride = null;
        ToolbarIconResolver.AssetLoaderOverride = null;
    }

    [Fact]
    public void EveryAsset_HasARecordedRealEmojiVariant()
    {
        Assert.Equal(
            ExpectedMappings.Select(mapping => mapping.Asset).Order(StringComparer.Ordinal),
            AssetEmojiMapping.AssetPaths.Order(StringComparer.Ordinal));
        foreach (var (asset, emoji, _) in ExpectedMappings)
        {
            Assert.Equal(emoji, AssetEmojiMapping.EmojiFor(asset));
        }
    }

    [Fact]
    public void EveryEmojiVariant_ResolvesThroughTheTwemojiLookup()
    {
        foreach (var (asset, emoji, artwork) in ExpectedMappings)
        {
            Assert.Equal(artwork, TwemojiAssetCatalog.FindByEmoji(emoji)?.Name);
            var image = Assert.IsType<DrawingImage>(AssetEmojiMapping.Load(asset));
            Assert.True(image.Size.Width > 0);
            Assert.True(image.Size.Height > 0);
            Assert.Same(image, AssetEmojiMapping.Load(asset));
            Assert.Same(image, IconArtworkResolver.Shared.ResolveEmoji(emoji));
        }
    }

    [Fact]
    public void UnknownAssetPath_HasNoEmojiVariant()
    {
        Assert.Null(AssetEmojiMapping.Load("/Assets/plugin-custom.png"));
    }

    [Fact]
    public void ReplacedAssets_ShipOnlyTheWindowChromeIcon()
    {
        var assets = Path.Combine(FindRepoRoot(), "src", "SkyCD.App", "Assets");
        var shipped = Directory.EnumerateFiles(assets, "*", SearchOption.AllDirectories)
            .Select(file => Path.GetRelativePath(assets, file).Replace('\\', '/'))
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(["skycd.ico"], shipped);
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

        throw new InvalidOperationException("Could not locate repository root.");
    }

    [Fact]
    public void Resolver_PaintsMappedAssetPathsWithTwemojiArtwork()
    {
        ToolbarIconResolver.GlyphLoaderOverride = key =>
            throw new InvalidOperationException($"Unexpected glyph lookup for '{key}'.");
        ToolbarIconResolver.AssetLoaderOverride = path =>
            throw new InvalidOperationException($"Unexpected bitmap load for '{path}'.");

        foreach (var (asset, _, _) in ExpectedMappings)
        {
            var image = ToolbarIconResolver.Resolve(asset);
            Assert.Same(AssetEmojiMapping.Load(asset), image);
            Assert.Same(image, ToolbarIconResolver.Resolve(asset));
        }
    }

    [Fact]
    public void DefaultFileIcon_PaintsTheMediaEmojiVariant()
    {
        var fallback = CatalogIconConverter.Resolve(null);

        Assert.IsType<DrawingImage>(fallback);
        Assert.Same(AssetEmojiMapping.Load(AssetEmojiMapping.DefaultFileIconAsset), fallback);
    }
}
