using System;
using SkiaSharp;
using System.Runtime.InteropServices;

namespace SkyCD.Files.IconResolver;

internal sealed class MacDesktopIconProvider : IFileExtensionIconProvider
{
    private const string ObjC = "/usr/lib/libobjc.A.dylib";
    private const string AppKit = "/System/Library/Frameworks/AppKit.framework/AppKit";
    private const string UniformTypeIdentifiers =
        "/System/Library/Frameworks/UniformTypeIdentifiers.framework/UniformTypeIdentifiers";
    private const int BitmapFileTypePng = 4;
    private static readonly Lazy<bool> FrameworksLoaded = new(() =>
        NativeLibrary.TryLoad(AppKit, out _) && NativeLibrary.TryLoad(UniformTypeIdentifiers, out _));

    internal static MacDesktopIconProvider Instance { get; } = new();

    public byte[]? ResolveExtensionIcon(string extension, int pixelSize = 16)
    {
        if (!OperatingSystem.IsMacOSVersionAtLeast(12) || !FrameworksLoaded.Value)
        {
            return null;
        }

        var pool = objc_autoreleasePoolPush();
        try
        {
            var suffix = SendUtf8(objc_getClass("NSString"), sel_registerName("stringWithUTF8String:"), extension);
            var contentType = Send(objc_getClass("UTType"), sel_registerName("typeWithFilenameExtension:"), suffix);
            if (contentType == 0)
            {
                return null;
            }

            var workspace = Send(objc_getClass("NSWorkspace"), sel_registerName("sharedWorkspace"));
            var application = Send(workspace, sel_registerName("URLForApplicationToOpenContentType:"), contentType);
            if (application == 0)
            {
                return null;
            }

            var path = Send(application, sel_registerName("path"));
            var image = Send(workspace, sel_registerName("iconForFile:"), path);
            return DecodeImage(image, pixelSize);
        }
        finally
        {
            objc_autoreleasePoolPop(pool);
        }
    }

    private static byte[]? DecodeImage(nint image, int pixelSize)
    {
        var tiff = Send(image, sel_registerName("TIFFRepresentation"));
        if (tiff == 0)
        {
            return null;
        }

        var representation = Send(objc_getClass("NSBitmapImageRep"), sel_registerName("imageRepWithData:"), tiff);
        var properties = Send(objc_getClass("NSDictionary"), sel_registerName("dictionary"));
        var png = Send(representation, sel_registerName("representationUsingType:properties:"), BitmapFileTypePng, properties);
        if (png == 0)
        {
            return null;
        }

        var data = new byte[checked((int)Send(png, sel_registerName("length")))];
        Marshal.Copy(Send(png, sel_registerName("bytes")), data, 0, data.Length);
        using var bitmap = SKBitmap.Decode(data);
        if (bitmap is null)
        {
            return null;
        }

        var height = Math.Max(1, (int)Math.Round((double)bitmap.Height * pixelSize / bitmap.Width));
        using var scaled = bitmap.Resize(new SKImageInfo(pixelSize, height), new SKSamplingOptions(SKFilterMode.Linear));
        using var encoded = scaled?.Encode(SKEncodedImageFormat.Png, 100);
        return encoded?.ToArray();
    }

    [DllImport(ObjC)]
    private static extern nint objc_autoreleasePoolPush();

    [DllImport(ObjC)]
    private static extern void objc_autoreleasePoolPop(nint pool);

    [DllImport(ObjC)]
    private static extern nint objc_getClass(string name);

    [DllImport(ObjC)]
    private static extern nint sel_registerName(string name);

    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    private static extern nint Send(nint receiver, nint selector);

    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    private static extern nint Send(nint receiver, nint selector, nint argument);

    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    private static extern nint Send(nint receiver, nint selector, nint first, nint second);

    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    private static extern nint SendUtf8(nint receiver, nint selector, [MarshalAs(UnmanagedType.LPUTF8Str)] string argument);
}
