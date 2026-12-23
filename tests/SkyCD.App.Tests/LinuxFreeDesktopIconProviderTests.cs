using System;
using System.IO;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Media;
using BitMiracle.LibTiff.Classic;
using Avalonia.Platform;
using SkyCD.App.Converters;
using SkyCD.Icons;
using DesktopIconProvider = SkyCD.IO.IconResolver.IFileExtensionIconProvider;
using NativeIconResolver = SkyCD.IO.IconResolver.FileIconResolver;
using LinuxDesktopAssociation = SkyCD.IO.IconResolver.LinuxDesktopAssociation;
using LinuxFreeDesktopIconProvider = SkyCD.IO.IconResolver.LinuxFreeDesktopIconProvider;
using SkyCD.TestSupport;
using Xunit;

namespace SkyCD.App.Tests;

public sealed class LinuxFreeDesktopIconProviderTests : IDisposable
{
    private static readonly byte[] SamplePngBytes = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==");

    private readonly TestWorkspace workspace = new();
    private readonly DesktopIconProvider? originalDesktopProvider = NativeIconResolver.DesktopProvider;

    private string _testTempDir => workspace.Root;

    static LinuxFreeDesktopIconProviderTests()
    {
        var builder = AppBuilder.Configure<Application>()
            .UseStandardRuntimePlatformSubsystem()
            .UseSkia();
        builder.RuntimePlatformServicesInitializer?.Invoke();
        builder.RenderingSubsystemInitializer?.Invoke();
    }

    public LinuxFreeDesktopIconProviderTests()
    {
        NativeIconResolver.DesktopProvider = LinuxFreeDesktopIconProvider.Instance;
        LinuxFreeDesktopIconProvider.Instance.ApplicationIconNames = _ => [];
        CatalogIconConverter.ClearCache();
    }

    public void Dispose()
    {
        LinuxFreeDesktopIconProvider.Instance.SearchDirectories = null;
        LinuxFreeDesktopIconProvider.Instance.ExplicitThemeName = null;
        LinuxFreeDesktopIconProvider.Instance.MimeGlobsPaths = null;
        LinuxFreeDesktopIconProvider.Instance.EnvironmentVariableReader = null;
        LinuxFreeDesktopIconProvider.Instance.FileExistsPredicate = null;
        LinuxFreeDesktopIconProvider.Instance.DirectoryExistsPredicate = null;
        LinuxFreeDesktopIconProvider.Instance.ForceEnable = false;
        LinuxFreeDesktopIconProvider.Instance.ApplicationIconNames = LinuxDesktopAssociation.GetIconNames;
        NativeIconResolver.DesktopProvider = originalDesktopProvider;

        CatalogIconConverter.ClearCache();
        CatalogIconConverter.CustomResolver = null;

        workspace.Dispose();
    }

    [Fact]
    public void GetCandidateIconNames_ResolvesStandardMimeAndLegacyNames()
    {
        var provider = new LinuxFreeDesktopIconProvider();

        var pdfCandidates = provider.GetCandidateIconNames("pdf");
        Assert.Contains("application-pdf", pdfCandidates);
        Assert.Contains("gnome-mime-application-pdf", pdfCandidates);
        Assert.Contains("x-office-document", pdfCandidates);
        Assert.Contains("pdf", pdfCandidates);

        var pngCandidates = provider.GetCandidateIconNames("png");
        Assert.Contains("image-png", pngCandidates);
        Assert.Contains("image-x-generic", pngCandidates);

        var zipCandidates = provider.GetCandidateIconNames("zip");
        Assert.Contains("application-zip", zipCandidates);
        Assert.Contains("package-x-generic", zipCandidates);

        var csCandidates = provider.GetCandidateIconNames("cs");
        Assert.Contains("text-x-csharp", csCandidates);
        Assert.Contains("text-x-generic", csCandidates);
    }

    [Fact]
    public void MimeGlobs_ParsesCustomGlobsFileAndAugmentsCandidates()
    {
        var globsFile = Path.Combine(_testTempDir, "globs2");
        File.WriteAllLines(globsFile,
        [
            "# Custom MIME globs",
            "50:application/x-custom-report:*.customreport:cs",
            "50:text/x-special-log:*.speciallog"
        ]);

        var provider = new LinuxFreeDesktopIconProvider
        {
            MimeGlobsPaths = [globsFile]
        };

        var customCandidates = provider.GetCandidateIconNames("customreport");
        Assert.Contains("application-x-custom-report", customCandidates);
        Assert.Contains("gnome-mime-application-x-custom-report", customCandidates);
        Assert.Contains("application-custom-report", customCandidates);
        Assert.Contains("application-x-generic", customCandidates);

        var logCandidates = provider.GetCandidateIconNames("speciallog");
        Assert.Contains("text-x-special-log", logCandidates);
    }

    [Fact]
    public void GetActiveThemeName_ReadsFromGtk3Settings()
    {
        var gtk3Dir = Path.Combine(_testTempDir, ".config", "gtk-3.0");
        Directory.CreateDirectory(gtk3Dir);
        var settingsFile = Path.Combine(gtk3Dir, "settings.ini");
        File.WriteAllLines(settingsFile,
        [
            "[Settings]",
            "gtk-icon-theme-name=Papirus-Dark",
            "gtk-theme-name=Adwaita-dark"
        ]);

        var provider = new LinuxFreeDesktopIconProvider
        {
            EnvironmentVariableReader = key => key == "HOME" ? _testTempDir : null
        };

        var activeTheme = provider.GetActiveThemeName();
        Assert.Equal("Papirus-Dark", activeTheme);
    }

    [Fact]
    public void GetActiveThemeName_ReadsFromKdeGlobals()
    {
        var kdeDir = Path.Combine(_testTempDir, ".config");
        Directory.CreateDirectory(kdeDir);
        var kdeglobals = Path.Combine(kdeDir, "kdeglobals");
        File.WriteAllLines(kdeglobals,
        [
            "[General]",
            "ColorScheme=BreezeDark",
            "",
            "[Icons]",
            "Theme=breeze-dark"
        ]);

        var provider = new LinuxFreeDesktopIconProvider
        {
            EnvironmentVariableReader = key => key == "HOME" ? _testTempDir : null
        };

        var activeTheme = provider.GetActiveThemeName();
        Assert.Equal("breeze-dark", activeTheme);
    }

    [Fact]
    public void GetActiveThemeName_ReadsFromDesktopEnvironmentVariable()
    {
        var provider = new LinuxFreeDesktopIconProvider
        {
            EnvironmentVariableReader = key => key switch
            {
                "HOME" => Path.Combine(_testTempDir, "empty-home"),
                "XDG_CURRENT_DESKTOP" => "ubuntu:GNOME",
                _ => null
            }
        };

        var activeTheme = provider.GetActiveThemeName();
        Assert.Equal("Yaru", activeTheme);
    }

    [Fact]
    public void GetThemeInheritanceChain_TraversesIndexThemeInherits()
    {
        var iconsDir = Path.Combine(_testTempDir, "icons");
        var myThemeDir = Path.Combine(iconsDir, "MyCustomTheme");
        Directory.CreateDirectory(myThemeDir);

        File.WriteAllLines(Path.Combine(myThemeDir, "index.theme"),
        [
            "[Icon Theme]",
            "Name=MyCustomTheme",
            "Inherits=gnome,hicolor"
        ]);

        var provider = new LinuxFreeDesktopIconProvider
        {
            ExplicitThemeName = "MyCustomTheme",
            SearchDirectories = [iconsDir]
        };

        var chain = provider.GetThemeInheritanceChain();
        Assert.Equal("MyCustomTheme", chain[0]);
        Assert.Contains("gnome", chain);
        Assert.Contains("hicolor", chain);
    }

    [Fact]
    public void ResolveExtensionIcon_FindsIconInThemeDirectory()
    {
        var iconsDir = Path.Combine(_testTempDir, "icons");
        var themeDir = Path.Combine(iconsDir, "Adwaita", "16x16", "mimetypes");
        Directory.CreateDirectory(themeDir);

        var pdfIconPath = Path.Combine(themeDir, "application-pdf.png");
        File.WriteAllBytes(pdfIconPath, SamplePngBytes);

        var provider = new LinuxFreeDesktopIconProvider
        {
            ForceEnable = true,
            ApplicationIconNames = _ => [],
            ExplicitThemeName = "Adwaita",
            SearchDirectories = [iconsDir]
        };

        using var bitmap = Decode(provider.ResolveExtensionIcon("pdf")?.Data.ToArray());
        Assert.NotNull(bitmap);
        Assert.Equal(1, bitmap.PixelSize.Width);
        Assert.Equal(1, bitmap.PixelSize.Height);
    }

    [Fact]
    public void ResolveExtensionIcon_FallsBackToPixmapsDirectory()
    {
        var pixmapsDir = Path.Combine(_testTempDir, "pixmaps");
        Directory.CreateDirectory(pixmapsDir);

        var docxIconPath = Path.Combine(pixmapsDir, "application-msword.png");
        File.WriteAllBytes(docxIconPath, SamplePngBytes);

        var provider = new LinuxFreeDesktopIconProvider
        {
            ForceEnable = true,
            ApplicationIconNames = _ => [],
            ExplicitThemeName = "NonExistentTheme",
            SearchDirectories = [_testTempDir]
        };

        var bitmap = provider.ResolveExtensionIcon("docx");
        Assert.NotNull(bitmap);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ResolveExtensionIcon_PrefersDefaultApplicationIconOverMimeIcon(bool absoluteIconPath)
    {
        var iconsDir = Path.Combine(_testTempDir, "icons");
        var themeDir = Path.Combine(iconsDir, "Papirus", "16x16", "mimetypes");
        var applicationDir = Path.Combine(iconsDir, "hicolor", "16x16", "apps");
        Directory.CreateDirectory(themeDir);
        Directory.CreateDirectory(applicationDir);
        File.WriteAllBytes(Path.Combine(themeDir, "application-x-rar.png"), SamplePngBytes);
        var applicationIcon = Path.Combine(applicationDir, "archive-manager.png");
        using (var bitmap = new WriteableBitmap(new PixelSize(2, 2), new Vector(96, 96)))
        {
            bitmap.Save(applicationIcon, PngBitmapEncoderOptions.Default);
        }

        var provider = new LinuxFreeDesktopIconProvider
        {
            ForceEnable = true,
            ExplicitThemeName = "Papirus",
            SearchDirectories = [iconsDir],
            ApplicationIconNames = extension => extension == "rar"
                ? [absoluteIconPath ? applicationIcon : "archive-manager"]
                : []
        };

        using var associated = Decode(provider.ResolveExtensionIcon(".RAR")?.Data.ToArray());
        Assert.Equal(2, associated?.PixelSize.Width);

        File.Delete(applicationIcon);
        provider.ClearMimeCache();

        using var fallback = Decode(provider.ResolveExtensionIcon(".RAR")?.Data.ToArray());
        Assert.Equal(1, fallback?.PixelSize.Width);
    }

    [Fact]
    public void FileIconResolver_RendersAnSvgDesktopIconWithLeadingComment()
    {
        var path = Path.Combine(_testTempDir, "application.svg");
        File.WriteAllText(path, """
            <!-- theme artwork -->
            <svg xmlns="http://www.w3.org/2000/svg" width="12" height="6" viewBox="0 0 12 6">
                <path d="M0 0h12v6z" fill="#334455"/>
            </svg>
            """);
        var provider = LinuxFreeDesktopIconProvider.Instance;
        provider.ForceEnable = true;
        provider.SearchDirectories = [_testTempDir];
        provider.ApplicationIconNames = _ => [path];

        var image = Assert.IsType<DrawingImage>(FileIconResolver.ResolveExtension("svgtest", 16));
        Assert.Equal(new Size(12, 6), image.Size);
    }

    [Fact]
    public void FileIconResolver_ConvertsTiffDesktopIconAndPreservesAspectRatio()
    {
        var path = Path.Combine(_testTempDir, "application.tiff");
        using (var tiff = Tiff.Open(path, "w"))
        {
            tiff.SetField(TiffTag.IMAGEWIDTH, 2);
            tiff.SetField(TiffTag.IMAGELENGTH, 1);
            tiff.SetField(TiffTag.BITSPERSAMPLE, 8);
            tiff.SetField(TiffTag.SAMPLESPERPIXEL, 3);
            tiff.SetField(TiffTag.PHOTOMETRIC, Photometric.RGB);
            tiff.SetField(TiffTag.PLANARCONFIG, PlanarConfig.CONTIG);
            tiff.SetField(TiffTag.ORIENTATION, Orientation.TOPLEFT);
            tiff.SetField(TiffTag.ROWSPERSTRIP, 1);
            Assert.True(tiff.WriteScanline([255, 0, 0, 0, 255, 0], 0));
        }

        var provider = LinuxFreeDesktopIconProvider.Instance;
        provider.ForceEnable = true;
        provider.SearchDirectories = [_testTempDir];
        provider.ApplicationIconNames = _ => [path];

        var image = Assert.IsType<Bitmap>(FileIconResolver.ResolveExtension("tifftest", 16));
        Assert.Equal(new PixelSize(16, 8), image.PixelSize);
    }

    [Fact]
    public void FileIconCache_SharesAssociatedIconsByNormalizedExtensionAndViewSize()
    {
        var iconsDir = Path.Combine(_testTempDir, "icons");
        var provider = LinuxFreeDesktopIconProvider.Instance;
        provider.ForceEnable = true;
        provider.ExplicitThemeName = "Papirus";
        provider.SearchDirectories = [iconsDir];
        provider.ApplicationIconNames = _ => ["archive-manager"];

        foreach (var size in new[] { 16, 24, 32 })
        {
            var directory = Path.Combine(iconsDir, "Papirus", $"{size}x{size}", "apps");
            Directory.CreateDirectory(directory);
            using var bitmap = new WriteableBitmap(new PixelSize(size, size), new Vector(96, 96));
            bitmap.Save(Path.Combine(directory, "archive-manager.png"), PngBitmapEncoderOptions.Default);
        }

        var converter = new CatalogIconConverter();
        foreach (var size in new[] { 16, 32, 24 })
        {
            var icon = Assert.IsType<Bitmap>(converter.Convert(
                "ext:rar", typeof(Bitmap), size, System.Globalization.CultureInfo.InvariantCulture));
            Assert.Equal(size, icon.PixelSize.Width);
            Assert.Same(icon, FileIconResolver.ResolveExtension(".RAR", size));
            Assert.Same(icon, CatalogIconConverter.Resolve("ext:RAR", size));
            Assert.Same(icon, CatalogIconConverter.Resolve("missing.RAR", size));
        }

        var small = FileIconResolver.ResolveExtension("rar", 16);
        Assert.Same(small, CatalogIconConverter.Resolve("ext:rar", 16));

        File.Delete(Path.Combine(iconsDir, "Papirus", "16x16", "apps", "archive-manager.png"));
        Assert.Same(small, CatalogIconConverter.Resolve("ext:rar", 16));

        FileIconResolver.ClearCache();

        var refreshed = Assert.IsType<Bitmap>(CatalogIconConverter.Resolve("ext:rar", 16));
        Assert.Equal(24, refreshed.PixelSize.Width);
        Assert.Same(refreshed, CatalogIconConverter.Resolve("missing.RAR", 16));
        Assert.Same(refreshed, FileIconResolver.ResolveExtension(".RAR", 16));
    }

    [Fact]
    public void CatalogIconConverter_UsesSameGenericArtworkWhenDesktopHasNoAssociation()
    {
        LinuxFreeDesktopIconProvider.Instance.ForceEnable = true;
        LinuxFreeDesktopIconProvider.Instance.SearchDirectories = [_testTempDir];

        var generic = Assert.IsType<Bitmap>(FileIconResolver.ResolveExtension(null, 16));
        using var genericStream = new MemoryStream();
        generic.Save(genericStream, PngBitmapEncoderOptions.Default);
        genericStream.Position = 0;
        using var pixels = SkiaSharp.SKBitmap.Decode(genericStream);
        Assert.Contains(pixels.Pixels, pixel => pixel.Alpha > 0);
        foreach (var extension in new[] { "rar", "pdf", "docx", "mp3", "unknown" })
        {
            var image = Assert.IsType<Bitmap>(CatalogIconConverter.Resolve("ext:" + extension));
            Assert.Same(FileIconResolver.ResolveExtension(extension, 16), image);
            Assert.Equal(generic.PixelSize, image.PixelSize);
            using var actual = new MemoryStream();
            using var expected = new MemoryStream();
            image.Save(actual, PngBitmapEncoderOptions.Default);
            generic.Save(expected, PngBitmapEncoderOptions.Default);
            Assert.Equal(expected.ToArray(), actual.ToArray());
        }
    }

    [Fact]
    public void CatalogIconConverter_UsesGenericFileIconWhenNativeArtworkCannotBeDecoded()
    {
        var path = Path.Combine(_testTempDir, "invalid.svg");
        File.WriteAllText(path, "invalid SVG");
        var provider = LinuxFreeDesktopIconProvider.Instance;
        provider.ForceEnable = true;
        provider.SearchDirectories = [_testTempDir];
        provider.ApplicationIconNames = _ => [path];

        var image = Assert.IsType<Bitmap>(FileIconResolver.ResolveExtension("invalidicon", 16));
        var generic = Assert.IsType<Bitmap>(FileIconResolver.ResolveExtension(null, 16));
        using var actual = new MemoryStream();
        using var expected = new MemoryStream();
        image.Save(actual, PngBitmapEncoderOptions.Default);
        generic.Save(expected, PngBitmapEncoderOptions.Default);
        Assert.Equal(expected.ToArray(), actual.ToArray());
    }

    [Theory]
    [InlineData(SkyCD.Documents.CatalogDocument.InstallerIconGlyph, "msi")]
    [InlineData(SkyCD.Documents.CatalogDocument.PdfDocumentIconGlyph, "pdf")]
    public void CatalogIconConverter_UsesDesktopArtworkForFileTypeGlyph(string glyph, string extension)
    {
        var path = Path.Combine(_testTempDir, "application.png");
        File.WriteAllBytes(path, SamplePngBytes);
        var provider = LinuxFreeDesktopIconProvider.Instance;
        provider.ForceEnable = true;
        provider.SearchDirectories = [_testTempDir];
        provider.ApplicationIconNames = ext => ext == extension ? [path] : [];

        var image = Assert.IsType<Bitmap>(CatalogIconConverter.Resolve(glyph, 32));
        Assert.Same(FileIconResolver.ResolveExtension(extension, 32), image);
        Assert.Equal(new PixelSize(1, 1), image.PixelSize);
    }

    [Fact]
    public void CatalogIconConverter_WithLinuxProvider_ResolvesThemeIconAndFallsBack()
    {
        var iconsDir = Path.Combine(_testTempDir, "icons");
        var themeDir = Path.Combine(iconsDir, "Papirus", "16x16", "mimetypes");
        Directory.CreateDirectory(themeDir);

        var xlsIconPath = Path.Combine(themeDir, "x-office-spreadsheet.png");
        File.WriteAllBytes(xlsIconPath, SamplePngBytes);

        LinuxFreeDesktopIconProvider.Instance.ForceEnable = true;
        LinuxFreeDesktopIconProvider.Instance.ExplicitThemeName = "Papirus";
        LinuxFreeDesktopIconProvider.Instance.SearchDirectories = [iconsDir];

        // Resolves from FreeDesktop theme icon
        var xlsBitmap = (Bitmap?)CatalogIconConverter.Resolve("ext:xlsx");
        Assert.NotNull(xlsBitmap);
        Assert.Equal(1, xlsBitmap.PixelSize.Width);

        // Extension not in theme falls back to the resolver’s generic file icon.
        var rustBitmap = (Bitmap?)CatalogIconConverter.Resolve("ext:rs");
        Assert.NotNull(rustBitmap);
        Assert.Equal(16, rustBitmap.PixelSize.Width);
    }
    private static Bitmap? Decode(byte[]? png)
    {
        if (png is null)
        {
            return null;
        }

        using var stream = new MemoryStream(png, writable: false);
        return new Bitmap(stream);
    }
}
