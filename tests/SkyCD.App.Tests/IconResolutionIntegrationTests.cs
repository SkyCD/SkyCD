using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Microsoft.Win32;
using SkyCD.App.Converters;
using SkyCD.App.Icons;
using SkyCD.App.Views;
using SkyCD.Documents;
using SkyCD.Documents.Enum;
using SkyCD.Icons;
using SkyCD.Lookup.Twemoji;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Services;
using Xunit;
using Xunit.Sdk;

namespace SkyCD.App.Tests;

// Serialized with the other icon suites: they share the static ArtworkRenderer image cache whose
// DrawingImage instances are thread-affine, plus the converter/resolver static overrides.
[Collection("Icon artwork")]
public sealed class IconResolutionIntegrationTests : IDisposable
{
    static IconResolutionIntegrationTests()
    {
        var builder = AppBuilder.Configure<Application>()
            .UseStandardRuntimePlatformSubsystem()
            .UseSkia();
        builder.RuntimePlatformServicesInitializer?.Invoke();
        builder.RenderingSubsystemInitializer?.Invoke();
    }

    public IconResolutionIntegrationTests()
    {
        CatalogIconConverter.ClearCache();
        CatalogIconConverter.CustomResolver = null;
    }

    public void Dispose()
    {
        CatalogIconConverter.ClearCache();
        CatalogIconConverter.CustomResolver = null;
    }

    [Fact]
    public void CatalogDocument_IconGlyph_ResolvesCustomIconProperty()
    {
        var docWithBase64 = new CatalogDocument
        {
            Id = "doc-1",
            Name = "custom.dat",
            Type = CatalogDocumentType.File,
            Properties = new SkyCD.Documents.Collections.PropertiesCollection
            {
                ["Icon"] = "data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg=="
            }
        };

        Assert.Equal("data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==", docWithBase64.IconGlyph);

        var docWithByteArray = new CatalogDocument
        {
            Id = "doc-2",
            Name = "sample.bin",
            Type = CatalogDocumentType.File,
            Properties = new SkyCD.Documents.Collections.PropertiesCollection
            {
                ["Icon"] = new byte[] { 1, 2, 3, 4 }
            }
        };

        Assert.StartsWith("data:image/x-icon;base64,", docWithByteArray.IconGlyph, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void CatalogDocument_IconGlyph_ResolvesExtensionKeyForFiles()
    {
        var docPdf = new CatalogDocument
        {
            Id = "doc-pdf",
            Name = "Report.PDF",
            Type = CatalogDocumentType.File
        };
        Assert.Equal("ext:pdf", docPdf.IconGlyph);

        var docZip = new CatalogDocument
        {
            Id = "doc-zip",
            Name = "archive.tar.gz",
            Type = CatalogDocumentType.File
        };
        Assert.Equal("ext:gz", docZip.IconGlyph);

        var docNoExt = new CatalogDocument
        {
            Id = "doc-no-ext",
            Name = "Makefile",
            Type = CatalogDocumentType.File
        };
        Assert.Equal("file", docNoExt.IconGlyph);
    }

    [Fact]
    public void CatalogDocument_IconGlyph_ResolvesTypeGlyphForNonFiles()
    {
        var folder = new CatalogDocument
        {
            Id = "folder-1",
            Name = "My Folder",
            Type = CatalogDocumentType.Folder
        };
        Assert.Equal("folder", folder.IconGlyph);

        var media = new CatalogDocument
        {
            Id = "media-1",
            Name = "[Disk A]",
            Type = CatalogDocumentType.Media
        };
        Assert.Equal("video", media.IconGlyph);

        var netFolder = new CatalogDocument
        {
            Id = "net-1",
            Name = "Remote Share",
            Type = CatalogDocumentType.NetworkFolder
        };
        Assert.Equal("network-folder", netFolder.IconGlyph);
    }

    [Theory]
    [InlineData("pdf")]
    [InlineData("txt")]
    [InlineData("docx")]
    [InlineData("xlsx")]
    [InlineData("pptx")]
    [InlineData("cs")]
    [InlineData("js")]
    [InlineData("mp3")]
    [InlineData("mp4")]
    [InlineData("png")]
    [InlineData("zip")]
    [InlineData("iso")]
    [InlineData("exe")]
    [InlineData("db")]
    public void PortableExtensionIconProvider_ResolvesDistinctIconsForMultipleExtensions(string ext)
    {
        using var icon = SkiaSharp.SKBitmap.Decode(PortableExtensionIconProvider.Instance.ResolveExtensionIcon(ext));
        Assert.NotNull(icon);
        Assert.Equal(16, icon.Width);
        Assert.Equal(16, icon.Height);
    }

    [Fact]
    public void WindowsExtensionIcon_UsesTheRegisteredDefaultApplication()
    {
        if (!OperatingSystem.IsWindows())
        {
            throw SkipException.ForSkip("Requires the Windows registry and shell icon pipeline.");
        }

        // Register a unique test type without changing any existing associations.
        var progId = $"SkyCD.Tests.{Guid.NewGuid():N}";
        var extension = "." + progId[(progId.LastIndexOf('.') + 1)..];
        var application = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
        using var classes = Registry.CurrentUser.CreateSubKey(@"Software\Classes");
        try
        {
            using (var fileType = classes.CreateSubKey(extension))
            using (var openCommand = classes.CreateSubKey($@"{progId}\shell\open\command"))
            {
                fileType.SetValue(string.Empty, progId);
                openCommand.SetValue(string.Empty, $"\"{application}\" \"%1\"");
            }

            using var expected = FileIconResolver.ResolveWindowsPath(application, 32);
            var actual = Assert.IsType<Bitmap>(FileIconResolver.ResolveExtension(extension, 32));
            Assert.NotNull(expected);
            using var expectedPng = new MemoryStream();
            using var actualPng = new MemoryStream();
            expected.Save(expectedPng, PngBitmapEncoderOptions.Default);
            actual.Save(actualPng, PngBitmapEncoderOptions.Default);
            Assert.Equal(expectedPng.ToArray(), actualPng.ToArray());
        }
        finally
        {
            classes.DeleteSubKeyTree(extension, throwOnMissingSubKey: false);
            classes.DeleteSubKeyTree(progId, throwOnMissingSubKey: false);
        }
    }

    [Fact]
    public void CatalogIconConverter_RendersDocumentTypeAndCaptureFolderArtwork()
    {
        var keys = System.Enum.GetValues<CatalogDocumentType>()
            .Select(type => type.ResolveIconGlyph())
            .Append(CatalogDocument.CaptureFolderIconGlyph);

        foreach (var key in keys)
        {
            var image = Assert.IsType<Avalonia.Media.DrawingImage>(CatalogIconConverter.Resolve(key.ToUpperInvariant()));
            Assert.True(image.Size.Width > 0);
            Assert.True(image.Size.Height > 0);
            Assert.Same(image, CatalogIconConverter.Resolve(key));
        }
    }

    [Fact]
    public void CatalogIconConverter_DefaultFileIconPaintsTheMediaReplacement()
    {
        // Issue #3129: the deleted add-from-media.png resolves to the optical-disc Twemoji artwork.
        var fallback = Assert.IsType<Avalonia.Media.DrawingImage>(CatalogIconConverter.Resolve(null));
        Assert.Same(IconArtworkResolver.Shared.ResolveEmoji("💿"), fallback);
    }

    [Fact]
    public void IconArtworkResolver_SharesTwemojiImagesWithToolbarAndLanguagePicker()
    {
        var folder = Assert.IsType<Avalonia.Media.DrawingImage>(
            IconArtworkResolver.Shared.ResolveEmoji("📂"));
        Assert.Same(folder, TwemojiToolbarIcons.Load(ToolbarIconKeys.OpenCatalog));

        var globe = Assert.IsType<Avalonia.Media.DrawingImage>(
            IconArtworkResolver.Shared.ResolveEmoji("🌐"));
        Assert.Same(globe, TwemojiFlagArtwork.Paint(null));
        Assert.Same(globe, IconArtworkResolver.Shared.ResolveEmoji("🌐"));
    }

    [Theory]
    [InlineData("🚀", "rocket")]
    [InlineData("👩‍💻", "woman-technologist")]
    [InlineData("🛡️", "shield")]
    [InlineData("🛡", "shield")]
    public void IconArtworkResolver_ResolvesEmojiFromTheBundledCharacterMap(string emoji, string name)
    {
        Assert.Equal(name, TwemojiAssetCatalog.FindByEmoji(emoji)?.Name);
        var image = Assert.IsAssignableFrom<Avalonia.Media.IImage>(IconArtworkResolver.Shared.ResolveEmoji(emoji));
        Assert.True(image.Size.Width > 0);
        Assert.True(image.Size.Height > 0);
        Assert.Same(image, IconArtworkResolver.Shared.ResolveEmoji(emoji));
    }

    [Fact]
    public void IconArtworkResolver_ReusesDecodedPluginArtworkForTheSameReference()
    {
        var bytes = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==");

        var bitmap = Assert.IsType<Bitmap>(IconArtworkResolver.Shared.ResolveImage(bytes));

        Assert.Same(bitmap, IconArtworkResolver.Shared.ResolveImage(bytes));
        Assert.Throws<PluginIconResolutionException>(() => IconArtworkResolver.Shared.ResolveImage([1]));
    }

    [Fact]
    public void DesktopResolverCachesTheEmbeddedPluginIcon()
    {
        IPluginIconResolver resolver = IconArtworkResolver.Shared;
        var image = Assert.IsType<Bitmap>(resolver.ResolvePluginIcon<SkyCD.Plugin.Sample.CatalogFixture.JsonWriterFixture>());
        Assert.Same(image, resolver.ResolvePluginIcon<SkyCD.Plugin.Sample.CatalogFixture.JsonWriterFixture>());
        Assert.Throws<PluginIconResolutionException>(() => resolver.ResolvePluginIcon<IconResolutionIntegrationTests>());
    }

    [Fact]
    public void CatalogIconConverter_SupportsDeterministicCustomResolver()
    {
        var testBitmap = new WriteableBitmap(new PixelSize(16, 16), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);
        var testResolver = new MockTestIconResolver();
        testResolver.Register("ext:custom-ext", testBitmap);

        CatalogIconConverter.CustomResolver = testResolver;

        var converter = new CatalogIconConverter();
        var resolved = converter.Convert("ext:custom-ext", typeof(Bitmap), null, System.Globalization.CultureInfo.InvariantCulture);

        Assert.Same(testBitmap, resolved);
    }

    private const string Base64Png = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==";

    [Theory]
    [InlineData("")]
    [InlineData("base64:")]
    [InlineData("data:image/png;base64,")]
    public void EmbeddedIcon_LoadsThroughSharedLoaderAndConverter(string prefix)
    {
        var input = prefix + Base64Png;
        using var sharedBitmap = IconBitmapLoader.TryLoadEmbedded(input);
        using var converterBitmap = (Bitmap?)CatalogIconConverter.Resolve(input);

        Assert.NotNull(sharedBitmap);
        Assert.NotNull(converterBitmap);
        Assert.Equal(new PixelSize(1, 1), sharedBitmap.PixelSize);
        Assert.Equal(sharedBitmap.PixelSize, converterBitmap.PixelSize);
    }

    [Fact]
    public void FileIcon_LoadsThroughSharedLoaderAndConverter()
    {
        var path = Path.Combine(Path.GetTempPath(), $"skycd-icon-{Guid.NewGuid():N}.png");

        try
        {
            Assert.Null(IconBitmapLoader.TryLoadFile(path));
            File.WriteAllBytes(path, System.Convert.FromBase64String(Base64Png));

            using (var sharedBitmap = IconBitmapLoader.TryLoadFile(path))
            using (var converterBitmap = (Bitmap?)CatalogIconConverter.Resolve(path))
            {
                Assert.NotNull(sharedBitmap);
                Assert.NotNull(converterBitmap);
                Assert.Equal(new PixelSize(1, 1), sharedBitmap.PixelSize);
                Assert.Equal(sharedBitmap.PixelSize, converterBitmap.PixelSize);
            }

            CatalogIconConverter.ClearCache();
            File.WriteAllText(path, "corrupt image");
            Assert.Null(IconBitmapLoader.TryLoadFile(path));
            using var extensionIcon = new WriteableBitmap(new PixelSize(16, 16), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);
            var resolver = new MockTestIconResolver();
            resolver.Register("ext:png", extensionIcon);
            CatalogIconConverter.CustomResolver = resolver;
            Assert.Same(extensionIcon, CatalogIconConverter.Resolve(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void WindowsExecutableIcon_LoadsThroughSharedLoaderAndConverter()
    {
        if (!OperatingSystem.IsWindows())
        {
            throw SkipException.ForSkip("Requires the Windows executable icon loader.");
        }

        var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
        using var sharedBitmap = IconBitmapLoader.TryLoadFile(path, 32);
        using var converterBitmap = (Bitmap?)CatalogIconConverter.Resolve(path, 32);

        Assert.NotNull(sharedBitmap);
        Assert.NotNull(converterBitmap);
        Assert.Equal(sharedBitmap.PixelSize, converterBitmap.PixelSize);
    }

    [Theory]
    [InlineData("data:image/png;base64,invalid!")]
    [InlineData("base64:bm90IGFuIGltYWdl")]
    public void InvalidEmbeddedIcon_UsesConverterFallback(string input)
    {
        Assert.Null(IconBitmapLoader.TryLoadEmbedded(input));
        var fallback = CatalogIconConverter.Resolve(null);
        Assert.NotNull(fallback);
        Assert.Same(fallback, CatalogIconConverter.Resolve(input));
    }

    [Fact]
    public void CatalogIconConverter_HandlesMissingFileAndCorruptDataGracefullyWithoutThrowing()
    {
        var converter = new CatalogIconConverter();

        // Non-existent file path
        var nonExistentPath = Path.Combine(Path.GetTempPath(), "skycd-nonexistent-" + Guid.NewGuid().ToString("N") + ".png");
        var fromMissingFile = converter.Convert(nonExistentPath, typeof(Bitmap), null, System.Globalization.CultureInfo.InvariantCulture);
        Assert.NotNull(fromMissingFile); // Falls back to extension/default icon without throwing

        // Corrupt base64 string
        var fromCorruptBase64 = converter.Convert("data:image/png;base64,ThisIsNotValidBase64Data!#@$", typeof(Bitmap), null, System.Globalization.CultureInfo.InvariantCulture);
        Assert.NotNull(fromCorruptBase64); // Falls back safely without throwing

        // Null and empty inputs
        Assert.NotNull(converter.Convert(null, typeof(Bitmap), null, System.Globalization.CultureInfo.InvariantCulture));
        Assert.NotNull(converter.Convert("", typeof(Bitmap), null, System.Globalization.CultureInfo.InvariantCulture));
    }

    [Fact]
    public void CatalogIconConverter_CachesResultsAppropriately()
    {
        var converter = new CatalogIconConverter();

        var first = converter.Convert("ext:pdf", typeof(Bitmap), null, System.Globalization.CultureInfo.InvariantCulture);
        var second = converter.Convert("ext:pdf", typeof(Bitmap), null, System.Globalization.CultureInfo.InvariantCulture);

        Assert.NotNull(first);
        Assert.Same(first, second);

        CatalogIconConverter.ClearCache();

        var afterClear = converter.Convert("ext:pdf", typeof(Bitmap), null, System.Globalization.CultureInfo.InvariantCulture);
        Assert.NotNull(afterClear);
        Assert.NotSame(first, afterClear);
    }

    [Fact]
    public void BrowserTreeNode_And_BrowserItem_And_PropertiesDialog_ShareConsistentIconGlyph()
    {
        var customIcon = "data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==";

        var entries = new[]
        {
            new CatalogDocument
            {
                Id = "root",
                Name = "Root Media",
                Type = CatalogDocumentType.Media,
                Properties = new SkyCD.Documents.Collections.PropertiesCollection { ["Icon"] = customIcon }
            },
            new CatalogDocument
            {
                Id = "child-folder",
                ParentId = "root",
                Name = "Documents Folder",
                Type = CatalogDocumentType.Folder
            },
            new CatalogDocument
            {
                Id = "child-file",
                ParentId = "child-folder",
                Name = "Manual.pdf",
                Type = CatalogDocumentType.File
            }
        };

        var vm = MainWindowViewModel.CreateForInMemoryCatalog(entries);

        // Tree node icon consistency
        var rootTreeNode = Assert.Single(vm.TreeNodes);
        Assert.Equal(customIcon, rootTreeNode.IconGlyph);

        // Browser items icon consistency
        vm.SelectedTreeNode = rootTreeNode;
        var folderItem = vm.BrowserItems.Single(item => item.Id == "child-folder");
        Assert.Equal("folder", folderItem.IconGlyph);

        var childTreeNode = Assert.Single(rootTreeNode.Children);
        vm.SelectedTreeNode = childTreeNode;
        var fileItem = vm.BrowserItems.Single(item => item.Id == "child-file");
        Assert.Equal("ext:pdf", fileItem.IconGlyph);

        // Properties dialog consistency
        var propsVm = new PropertiesDialogViewModel(fileItem.Id, fileItem.Name, fileItem.IconGlyph, "", new SkyCD.Documents.Collections.PropertiesCollection());
        Assert.Equal("ext:pdf", propsVm.IconGlyph);
    }

    [Fact]
    public void ImportedCatalog_PreservesIconMetadata()
    {
        using var json = JsonDocument.Parse("""
            {"nodes":[
              {"nodeId":"root","parentId":null,"kind":"folder","name":"Root","sizeBytes":0},
              {"nodeId":"child","parentId":"root","kind":"file","name":"Image.png","sizeBytes":100,"icon":"data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg=="}
            ]}
            """);

        var entries = CatalogImportTests.Extract(json.RootElement);
        Assert.Equal(2, entries.Count);

        var child = entries.Single(e => e.Id == "child");
        Assert.True(child.Properties.ContainsKey("Icon"));
        Assert.StartsWith("data:image/png;base64,", child.IconGlyph);
    }

    private sealed class MockTestIconResolver : IIconResolver
    {
        private readonly Dictionary<string, Bitmap> _icons = new(StringComparer.OrdinalIgnoreCase);

        public void Register(string key, Bitmap bitmap)
        {
            _icons[key] = bitmap;
        }

        public Bitmap? ResolveIcon(string key)
        {
            return _icons.GetValueOrDefault(key);
        }
    }

    [Theory]
    [InlineData(null, "")]
    [InlineData("", "")]
    [InlineData(".PDF", "pdf")]
    [InlineData("  ExE  ", "exe")]
    [InlineData(".tar.gz", "tar.gz")]
    public void NormalizeExtension_TrimsDotsWhitespaceAndLowercases(string? extension, string expected) =>
        Assert.Equal(expected, FileIconResolver.NormalizeExtension(extension));

    [Theory]
    [InlineData("data:image/png;base64,iVBORw0KGgo=", true)]
    [InlineData("DATA:IMAGE/SVG+XML,<svg/>", true)]
    [InlineData("base64:iVBORw0KGgo=", true)]
    [InlineData("Base64:iVBORw0KGgo=", true)]
    [InlineData("ext:png", false)]
    [InlineData("/Assets/open.png", false)]
    [InlineData("", false)]
    public void HasEmbeddedDataPrefix_DetectsInlineImageData(string data, bool expected) =>
        Assert.Equal(expected, IconBitmapLoader.HasEmbeddedDataPrefix(data));

    [Fact]
    public void ResolveInstaller_PaintsTheDownloadArrowOverTheArchiveBox()
    {
        var installer = Assert.IsType<Bitmap>(FileIconResolver.ResolveInstaller());
        Assert.Equal(new PixelSize(16, 16), installer.PixelSize);

        using var arrow = SkiaSharp.SKBitmap.Decode(
            PortableExtensionIconProvider.Instance.ResolveExtensionIcon("installer"));
        using var archive = SkiaSharp.SKBitmap.Decode(
            PortableExtensionIconProvider.Instance.ResolveExtensionIcon("zip"));

        Assert.NotNull(arrow);
        Assert.NotNull(archive);
        var arrowPixel = arrow.GetPixel(7, 10);
        Assert.Equal(0xFF, arrowPixel.Alpha);
        Assert.Equal(0xFF, arrowPixel.Red);
        Assert.Equal(0xE6, arrowPixel.Green);
        Assert.Equal(0xB9, arrowPixel.Blue);
        Assert.NotEqual(archive.GetPixel(7, 10), arrowPixel);
    }

    [Fact]
    public void ResolvePdfDocument_PaintsTheDocumentBadge()
    {
        var pdf = Assert.IsType<Bitmap>(FileIconResolver.ResolvePdfDocument());
        Assert.Equal(new PixelSize(16, 16), pdf.PixelSize);
    }

    [Theory]
    [InlineData("pdf", 0xE5, 0x39, 0x35)]
    [InlineData("docx", 0x1E, 0x88, 0xE5)]
    [InlineData("xlsx", 0x43, 0xA0, 0x47)]
    [InlineData("mp3", 0xFF, 0xB3, 0x00)]
    [InlineData("mp4", 0x8E, 0x24, 0xAA)]
    [InlineData("png", 0xD8, 0x1B, 0x60)]
    [InlineData("cs", 0x5E, 0x35, 0xB1)]
    [InlineData("exe", 0x15, 0x65, 0xC0)]
    public void PortableExtensionIconProvider_PaintsCategoryBadgeColors(string ext, int r, int g, int b)
    {
        using var icon = SkiaSharp.SKBitmap.Decode(
            PortableExtensionIconProvider.Instance.ResolveExtensionIcon(ext));

        Assert.NotNull(icon);
        var badge = icon.GetPixel(7, 10);
        Assert.Equal(0xFF, badge.Alpha);
        Assert.Equal(r, badge.Red);
        Assert.Equal(g, badge.Green);
        Assert.Equal(b, badge.Blue);
    }
}
