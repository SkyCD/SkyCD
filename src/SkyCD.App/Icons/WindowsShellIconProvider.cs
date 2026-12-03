using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Vanara.PInvoke;
using static Vanara.PInvoke.Gdi32;
using static Vanara.PInvoke.Shell32;
using static Vanara.PInvoke.ShlwApi;
using static Vanara.PInvoke.User32;

namespace SkyCD.App.Icons;

public sealed class WindowsShellIconProvider : IFileExtensionIconProvider
{
    private static readonly Lazy<(int? Unassociated, int? Associated)> GenericIconIndices =
        new(() => OperatingSystem.IsWindows()
            ? (GetStockIconIndex(SHSTOCKICONID.SIID_DOCNOASSOC), GetStockIconIndex(SHSTOCKICONID.SIID_DOCASSOC))
            : default);

    public static WindowsShellIconProvider Instance { get; } = new();

    public Bitmap? ResolveExtensionIcon(string extension, int pixelSize = 16)
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        var normalized = (extension ?? string.Empty).Trim().TrimStart('.');
        if (string.IsNullOrWhiteSpace(normalized))
        {
            return null;
        }

        var fileExtension = "." + normalized;
        var application = GetAssociatedExecutable(fileExtension);
        if (application is not null && File.Exists(application))
        {
            var icon = ResolvePathIcon(application, pixelSize);
            if (icon is not null)
            {
                return icon;
            }
        }

        return GetShellIcon(fileExtension, isExtension: true, pixelSize);
    }

    public Bitmap? ResolvePathIcon(string path, int pixelSize = 16)
    {
        if (!OperatingSystem.IsWindows() || string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        return GetShellIcon(path, isExtension: false, pixelSize);
    }

    [SupportedOSPlatform("windows")]
    private static string? GetAssociatedExecutable(string extension)
    {
        uint length = 0;
        if (AssocQueryString(ASSOCF.ASSOCF_NONE, ASSOCSTR.ASSOCSTR_EXECUTABLE, extension, null, null, ref length) != HRESULT.S_FALSE || length == 0)
        {
            return null;
        }

        var path = new StringBuilder((int)length);
        return AssocQueryString(ASSOCF.ASSOCF_NONE, ASSOCSTR.ASSOCSTR_EXECUTABLE, extension, null, path, ref length) == HRESULT.S_OK
            ? path.ToString()
            : null;
    }

    [SupportedOSPlatform("windows")]
    private static Bitmap? GetShellIcon(string pathOrExt, bool isExtension, int pixelSize)
    {
        var psfi = new SHFILEINFO();
        var flags = SHGFI.SHGFI_ICON | (pixelSize <= 16 ? SHGFI.SHGFI_SMALLICON : SHGFI.SHGFI_LARGEICON);
        FileAttributes attrs = 0;

        if (isExtension)
        {
            flags |= SHGFI.SHGFI_USEFILEATTRIBUTES;
            attrs = FileAttributes.Normal;
        }

        var result = SHGetFileInfo(pathOrExt, attrs, ref psfi, Marshal.SizeOf<SHFILEINFO>(), flags);
        if (result == IntPtr.Zero || psfi.hIcon.IsNull)
        {
            return null;
        }

        try
        {
            if (isExtension)
            {
                var (unassociated, associated) = GenericIconIndices.Value;
                if (psfi.iIcon == unassociated || psfi.iIcon == associated)
                {
                    return null;
                }
            }

            return CreateBitmapFromHIcon(psfi.hIcon);
        }
        catch
        {
            return null;
        }
        finally
        {
            DestroyIcon(psfi.hIcon);
        }
    }

    [SupportedOSPlatform("windows")]
    private static int? GetStockIconIndex(SHSTOCKICONID stockIconId)
    {
        var info = SHSTOCKICONINFO.Default;
        return SHGetStockIconInfo(stockIconId, SHGSI.SHGSI_SYSICONINDEX, ref info).Succeeded
            ? info.iSysImageIndex
            : null;
    }

    [SupportedOSPlatform("windows")]
    private static Bitmap? CreateBitmapFromHIcon(HICON hIcon)
    {
        using var iconInfo = new ICONINFO();
        if (!GetIconInfo(hIcon, iconInfo))
        {
            return null;
        }

        var hasColor = !iconInfo.hbmColor.IsNull;
        var source = hasColor ? iconInfo.hbmColor : iconInfo.hbmMask;
        if (source.IsNull)
        {
            return null;
        }

        var dimensions = GetObject<BITMAP>(source);
        var width = dimensions.bmWidth;
        var height = hasColor ? dimensions.bmHeight : dimensions.bmHeight / 2;
        if (width <= 0 || height <= 0)
        {
            return null;
        }

        using var dc = CreateCompatibleDC(default);
        var pixelInfo = new BITMAPINFO(width, -height, 32);
        // GetDIBits expects the size of the header alone, without the color table.
        pixelInfo.bmiHeader.biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>();
        var pixels = new byte[width * height * 4];
        if (dc.IsInvalid ||
            GetDIBits(dc, source, 0, (uint)height, pixels, ref pixelInfo, DIBColorMode.DIB_RGB_COLORS) == 0)
        {
            return null;
        }

        var hasAlpha = false;
        for (var index = 3; index < pixels.Length; index += 4)
        {
            if (pixels[index] != 0)
            {
                hasAlpha = true;
                break;
            }
        }

        if (!hasAlpha)
        {
            for (var index = 3; index < pixels.Length; index += 4)
            {
                pixels[index] = 255;
            }
        }

        var bitmap = new WriteableBitmap(
            new PixelSize(width, height),
            new Vector(96, 96),
            PixelFormat.Bgra8888,
            AlphaFormat.Premul);

        using var frameBuffer = bitmap.Lock();
        Marshal.Copy(pixels, 0, frameBuffer.Address, pixels.Length);
        return bitmap;
    }
}
