using System.IO;
using System.Runtime.CompilerServices;
using Avalonia.Media.Imaging;
using Resolver = SkyCD.Files.IconResolver.FileIconResolver;

namespace SkyCD.Icons;

public static class FileIconResolver
{
    private static readonly ConditionalWeakTable<byte[], Bitmap> Bitmaps = new();

    public static Bitmap? ResolveExtension(string? extension, int pixelSize = 16) =>
        Resolver.ResolveExtensionBytes(extension, pixelSize) is { } png ? Bitmaps.GetValue(png, Decode) : null;

    public static void ClearCache() => Resolver.ClearCache();

    public static string NormalizeExtension(string? extension) => Resolver.NormalizeExtension(extension);

    public static Bitmap? ResolveWindowsPath(string path, int pixelSize = 16) =>
        Resolver.ResolveWindowsPath(path, pixelSize) is { } png ? Decode(png) : null;

    public static Bitmap? ResolveInstaller(int pixelSize = 16) =>
        Resolver.ResolveInstaller(pixelSize) is { } png ? Decode(png) : null;

    public static Bitmap? ResolvePdfDocument() =>
        Resolver.ResolvePdfDocument() is { } png ? Decode(png) : null;

    private static Bitmap Decode(byte[] png)
    {
        using var stream = new MemoryStream(png, writable: false);
        return new Bitmap(stream);
    }
}
