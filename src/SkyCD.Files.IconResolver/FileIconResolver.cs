using System;
using System.Collections.Concurrent;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;
using SkyCD.Files.IconResolver.Exceptions;
using SkyCD.Files.IconResolver.Models;
using SkyCD.Files.IconResolver.Parsing;

namespace SkyCD.Files.IconResolver;

/// <summary>Resolves desktop file icons and supplies portable icons when a desktop icon is unavailable.</summary>
public static class FileIconResolver
{
    internal const int MaximumExecutableIconSize = 128;
    private static ConcurrentDictionary<(string Extension, int PixelSize), Lazy<byte[]?>> extensionIcons = new();

    /// <summary>Returns a PNG for a desktop file type, using a built-in fallback when needed.</summary>
    /// <remarks>The returned bytes are shared. The requested size is a preference for desktop icons.</remarks>
    public static ReadOnlyMemory<byte>? ResolveExtension(string? extension, int pixelSize = 16)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(pixelSize, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(pixelSize, 256);
        return ResolveExtensionBytes(extension, pixelSize) is { } png ? new ReadOnlyMemory<byte>(png) : null;
    }

    /// <summary>Reads the embedded icon of a Windows PE file without executing it.</summary>
    public static async Task<byte[]?> ExtractExecutableIconAsync(
        string path,
        int pixelSize = 128,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var file = File.OpenHandle(path, options: FileOptions.Asynchronous | FileOptions.RandomAccess);
        return await ExtractExecutableIconCoreAsync(
            RandomAccess.GetLength(file),
            (offset, buffer, token) => ReadFileRangeAsync(file, offset, buffer, token),
            pixelSize,
            cancellationToken).ConfigureAwait(false);
    }

    private static async ValueTask ReadFileRangeAsync(
        SafeFileHandle file, long offset, Memory<byte> buffer, CancellationToken token)
    {
        while (!buffer.IsEmpty)
        {
            var count = await RandomAccess.ReadAsync(file, buffer, offset, token).ConfigureAwait(false);
            if (count == 0)
            {
                throw new EndOfStreamException();
            }

            offset += count;
            buffer = buffer[count..];
        }
    }

    /// <summary>Reads the embedded icon of a Windows PE file on any supported platform.</summary>
    /// <remarks>The callback opens a readable stream at the requested offset. The resolver disposes each stream.</remarks>
    public static Task<byte[]?> ExtractExecutableIconAsync(
        long length,
        Func<long, int, Stream> openRange,
        int pixelSize = 128,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(openRange);
        return ExtractExecutableIconCoreAsync(length, async (offset, buffer, token) =>
        {
            using var range = openRange(offset, buffer.Length);
            await range.ReadExactlyAsync(buffer, token).ConfigureAwait(false);
        }, pixelSize, cancellationToken);
    }

    private static async Task<byte[]?> ExtractExecutableIconCoreAsync(
        long length,
        Func<long, Memory<byte>, CancellationToken, ValueTask> readRange,
        int pixelSize,
        CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(length);
        ArgumentOutOfRangeException.ThrowIfLessThan(pixelSize, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(pixelSize, MaximumExecutableIconSize);
        cancellationToken.ThrowIfCancellationRequested();

        const long maximumLength = 64L * 1024 * 1024;
        if (length > maximumLength)
        {
            return null;
        }

        var source = new ExecutableSource(readRange, length);
        try
        {
            var image = await ExecutableImage.ReadAsync(source, cancellationToken).ConfigureAwait(false);
            if (!image.IsPortableExecutable || !image.HasResources)
            {
                return null;
            }

            var resources = await ExecutableResources.ReadAsync(image, source, cancellationToken).ConfigureAwait(false);
            var result = await ExecutableIconExtractor.ExtractAsync(source, resources, pixelSize, cancellationToken)
                .ConfigureAwait(false);
            return result.Png;
        }
        catch (ExecutableReadException)
        {
            return null;
        }
    }

    /// <summary>Gets a cached PNG for the Avalonia adapter.</summary>
    internal static byte[]? ResolveExtensionBytes(string? extension, int pixelSize = 16)
    {
        var normalized = NormalizeExtension(extension);
        return Volatile.Read(ref extensionIcons)
            .GetOrAdd((normalized, pixelSize), static key =>
                new Lazy<byte[]?>(() => ResolveExtensionUncached(key.Extension, key.PixelSize)))
            .Value;
    }

    /// <summary>Refreshes subsequent extension lookups while existing images stay usable.</summary>
    public static void ClearCache()
    {
        LinuxFreeDesktopIconProvider.Instance.ClearMimeCache();
        Interlocked.Exchange(ref extensionIcons, new());
    }

    internal static string NormalizeExtension(string? extension)
    {
        var normalized = (extension ?? string.Empty).Trim().TrimStart('.').ToLowerInvariant();
        return normalized.AsSpan().ContainsAny('/', '\\', '\0') ? string.Empty : normalized;
    }

    private static byte[]? ResolveExtensionUncached(string extension, int pixelSize)
    {
        IFileExtensionIconProvider? desktopProvider = null;
        if (LinuxFreeDesktopIconProvider.Instance.IsEnabled)
        {
            desktopProvider = LinuxFreeDesktopIconProvider.Instance;
        }
        else if (OperatingSystem.IsWindows())
        {
            desktopProvider = WindowsShellIconProvider.Instance;
        }
        else if (OperatingSystem.IsMacOS())
        {
            desktopProvider = MacDesktopIconProvider.Instance;
        }

        try
        {
            if (desktopProvider?.ResolveExtensionIcon(extension, pixelSize) is { } desktopIcon)
            {
                return desktopIcon;
            }
        }
        catch
        {
            // Fall back gracefully if desktop icon lookup fails.
        }

        return PortableExtensionIconProvider.Instance.ResolveExtensionIcon(extension, pixelSize);
    }

    internal static byte[]? ResolveWindowsPath(string path, int pixelSize = 16) =>
        WindowsShellIconProvider.Instance.ResolvePathIcon(path, pixelSize);

    internal static byte[]? ResolveInstaller(int pixelSize = 16) =>
        PortableExtensionIconProvider.Instance.ResolveExtensionIcon("installer", pixelSize);

    internal static byte[]? ResolvePdfDocument() =>
        PortableExtensionIconProvider.Instance.ResolveExtensionIcon("pdf");
}
