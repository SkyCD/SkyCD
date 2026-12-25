using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Versioning;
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
using SkyCD.Imaging;
using SkyCD.Lookup.Twemoji;
using SkyCD.Presentation.ViewModels;
using SkyCD.Presentation.Icons;
using SkyCD.SDK.UI;
using SkyCD.SDK.UI.Exceptions;
using SkyCD.TestSupport;
using Xunit;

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

    [WindowsFact("Requires the Windows registry and shell icon pipeline.")]
    [SupportedOSPlatform("windows")]
    public void WindowsExtensionIcon_UsesTheRegisteredDefaultApplication()
    {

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

            var nativeIcon = SkyCD.IO.IconResolver.FileIconResolver.ResolveWindowsPath(application, 32);
            Assert.NotNull(nativeIcon);
            using var expected = BitmapLoader.TryLoadBytes(nativeIcon.Data);
            var actual = Assert.IsType<Bitmap>(FileTypeIconResolver.ResolveExtension(extension, 32));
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
        Assert.Same(folder, IconArtworkResolver.TryResolveImage(BuiltInToolbarArtwork.OpenCatalog));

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
        using var sharedBitmap = BitmapLoader.TryLoadEmbedded(input);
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
            Assert.Null(BitmapLoader.TryLoadFile(path));
            File.WriteAllBytes(path, System.Convert.FromBase64String(Base64Png));

            using (var sharedBitmap = BitmapLoader.TryLoadFile(path))
            using (var converterBitmap = (Bitmap?)CatalogIconConverter.Resolve(path))
            {
                Assert.NotNull(sharedBitmap);
                Assert.NotNull(converterBitmap);
                Assert.Equal(new PixelSize(1, 1), sharedBitmap.PixelSize);
                Assert.Equal(sharedBitmap.PixelSize, converterBitmap.PixelSize);
            }

            CatalogIconConverter.ClearCache();
            File.WriteAllText(path, "corrupt image");
            Assert.Null(BitmapLoader.TryLoadFile(path));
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

    [Theory]
    [InlineData("exe")]
    [InlineData("dll")]
    public void ExecutableFilePath_UsesNormalExtensionResolution(string extension)
    {
        var path = Path.Combine(Path.GetTempPath(), $"skycd-icon-{Guid.NewGuid():N}.{extension}");
        try
        {
            File.WriteAllText(path, "not an image");
            var extensionIcon = FileTypeIconResolver.ResolveExtension(extension, 32);
            Assert.NotNull(extensionIcon);
            Assert.Same(extensionIcon, CatalogIconConverter.Resolve(path, 32));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Theory]
    [InlineData("data:image/png;base64,invalid!")]
    [InlineData("base64:bm90IGFuIGltYWdl")]
    public void InvalidEmbeddedIcon_UsesConverterFallback(string input)
    {
        Assert.Null(BitmapLoader.TryLoadEmbedded(input));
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
    [InlineData("data:image/png;base64,iVBORw0KGgo=", true)]
    [InlineData("DATA:IMAGE/SVG+XML,<svg/>", true)]
    [InlineData("base64:iVBORw0KGgo=", true)]
    [InlineData("Base64:iVBORw0KGgo=", true)]
    [InlineData("ext:png", false)]
    [InlineData("/Assets/open.png", false)]
    [InlineData("", false)]
    public void HasEmbeddedDataPrefix_DetectsInlineImageData(string data, bool expected) =>
        Assert.Equal(expected, BitmapLoader.HasEmbeddedDataPrefix(data));

    [Theory]
    [InlineData("installer", "exe")]
    [InlineData("installer", "msi")]
    [InlineData("pdf-document", "pdf")]
    public void LegacyFileTypeMarker_UsesActualFilenameAssociation(string marker, string extension)
    {
        var document = new CatalogDocument
        {
            Id = "legacy-file",
            Name = "file." + extension,
            Type = CatalogDocumentType.File,
            Properties = new SkyCD.Documents.Collections.PropertiesCollection { ["Icon"] = marker }
        };
        Assert.Equal("ext:" + extension, document.IconGlyph);
        var expected = FileTypeIconResolver.ResolveExtension(extension, 32);
        Assert.NotNull(expected);
        Assert.Same(expected, CatalogIconConverter.Resolve(document.IconGlyph, 32));
    }
}
