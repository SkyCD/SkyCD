using System;

namespace SkyCD.Presentation.MediaCache;

internal static class MediaPreviewFormat
{
    internal static string? Detect(ReadOnlySpan<byte> header)
    {
        if (header.StartsWith<byte>([0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a])) return "image/png";
        if (header.StartsWith<byte>([0xff, 0xd8, 0xff])) return "image/jpeg";
        if (header.StartsWith("GIF87a"u8) || header.StartsWith("GIF89a"u8)) return "image/gif";
        if (header.StartsWith("RIFF"u8) && header.Length >= 12 && header[8..].StartsWith("WEBP"u8)) return "image/webp";
        if (header.StartsWith("BM"u8)) return "image/bmp";
        if (header.StartsWith("II*\0"u8) || header.StartsWith("MM\0*"u8)) return "image/tiff";
        if (header.StartsWith<byte>([0x00, 0x00, 0x01, 0x00])) return "image/x-icon";
        return null;
    }
}
