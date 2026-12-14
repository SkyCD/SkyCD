using System;
using System.Collections.Concurrent;
using System.IO;
using System.Threading;
using Avalonia.Media.Imaging;
using Resolver = SkyCD.Files.IconResolver.FileIconResolver;

namespace SkyCD.Icons;

public static class FileIconResolver
{
    private static ConcurrentDictionary<ReadOnlyMemory<byte>, Lazy<Bitmap>> bitmaps = new();

    public static Bitmap? ResolveExtension(string? extension, int pixelSize = 16) =>
        Resolver.ResolveExtension(extension, pixelSize) is { } png
            ? Volatile.Read(ref bitmaps).GetOrAdd(png.Data, static bytes => new Lazy<Bitmap>(() => Decode(bytes))).Value
            : null;

    public static void ClearCache()
    {
        Resolver.ClearCache();
        Interlocked.Exchange(ref bitmaps, new());
    }

    public static string NormalizeExtension(string? extension) =>
        (extension ?? string.Empty).Trim().TrimStart('.').ToLowerInvariant();

    public static Bitmap? ResolveWindowsPath(string path, int pixelSize = 16) =>
        Resolver.ResolveWindowsPath(path, pixelSize) is { } png ? Decode(png.Data) : null;

    public static Bitmap? ResolveInstaller(int pixelSize = 16) =>
        Resolver.ResolveFallback("installer", pixelSize) is { } png ? Decode(png.Data) : null;

    public static Bitmap? ResolvePdfDocument() =>
        Resolver.ResolveFallback("pdf") is { } png ? Decode(png.Data) : null;

    private static Bitmap Decode(ReadOnlyMemory<byte> png)
    {
        using var stream = new MemoryStream(png.ToArray(), writable: false);
        return new Bitmap(stream);
    }
}
