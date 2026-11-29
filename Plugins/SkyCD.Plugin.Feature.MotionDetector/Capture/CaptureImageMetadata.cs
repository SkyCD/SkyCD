using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using OpenCvSharp;
using SkyCD.Plugin.Feature.MotionDetector.Models;

namespace SkyCD.Plugin.Feature.MotionDetector.Capture;

/// <summary>Embeds EXIF into freshly encoded images without a second encode.</summary>
internal static class CaptureImageMetadata
{
    public const string Software = CaptureFileMetadata.Software;
    private const int EntrySize = 12;
    private const int DirectoryOverhead = 6;
    private const int TiffHeaderSize = 8;

    public static void Write(Stream destination, ReadOnlySpan<byte> image, CaptureOutputFormat format, Size size,
        CaptureFileMetadata metadata)
    {
        if (format == CaptureOutputFormat.TIFF)
        {
            WriteTiff(destination, image, metadata);
            return;
        }

        using var profile = new MemoryStream();
        using var writer = new BinaryWriter(profile, Encoding.ASCII, leaveOpen: true);
        writer.Write("II"u8);
        writer.Write((ushort)42);
        writer.Write((uint)TiffHeaderSize);
        WriteDirectory(writer, TiffHeaderSize, [], 0, metadata);
        var exif = profile.GetBuffer().AsSpan(0, (int)profile.Length);

        switch (format)
        {
            case CaptureOutputFormat.JPEG:
                destination.Write(image[..2]);
                Span<byte> header = [0xff, 0xe1, 0, 0];
                BinaryPrimitives.WriteUInt16BigEndian(header[2..], checked((ushort)(exif.Length + 8)));
                destination.Write(header);
                destination.Write("Exif\0\0"u8);
                destination.Write(exif);
                destination.Write(image[2..]);
                break;
            case CaptureOutputFormat.PNG:
                WritePng(destination, image, exif);
                break;
            case CaptureOutputFormat.WEBP:
                WriteWebP(destination, image, exif, size);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(format));
        }
    }

    private static void WriteTiff(Stream destination, ReadOnlySpan<byte> image, CaptureFileMetadata metadata)
    {
        if (!image.StartsWith("II*\0"u8))
        {
            throw new InvalidDataException("Expected the OpenCV little-endian TIFF encoding.");
        }

        var originalOffset = checked((int)BinaryPrimitives.ReadUInt32LittleEndian(image[4..]));
        var entryCount = BinaryPrimitives.ReadUInt16LittleEndian(image[originalOffset..]);
        var entries = new List<byte[]>(entryCount);
        var offset = originalOffset + 2;
        for (var index = 0; index < entryCount; index++, offset += EntrySize)
        {
            var entry = image.Slice(offset, EntrySize);
            if (BinaryPrimitives.ReadUInt16LittleEndian(entry) is not (0x010e or 0x0131 or 0x0132 or 0x8825))
            {
                entries.Add(entry.ToArray());
            }
        }

        var directoryOffset = checked((uint)(image.Length + (image.Length & 1)));
        var next = BinaryPrimitives.ReadUInt32LittleEndian(image[offset..]);
        destination.Write(image[..4]);
        using var writer = new BinaryWriter(destination, Encoding.ASCII, leaveOpen: true);
        writer.Write(directoryOffset);
        destination.Write(image[TiffHeaderSize..]);
        if ((image.Length & 1) != 0)
        {
            writer.Write((byte)0);
        }
        WriteDirectory(writer, directoryOffset, entries, next, metadata);
    }

    private static void WriteDirectory(BinaryWriter writer, uint directoryOffset, List<byte[]> original, uint next,
        CaptureFileMetadata metadata)
    {
        var values = new SortedDictionary<ushort, byte[]>
        {
            [0x0131] = Encoding.ASCII.GetBytes(Software + "\0"),
            [0x0132] = Encoding.ASCII.GetBytes(metadata.CapturedAt.ToString("yyyy:MM:dd HH:mm:ss", CultureInfo.InvariantCulture) + "\0")
        };
        if (metadata.Source is { } source)
        {
            values[0x010e] = Encoding.ASCII.GetBytes("Source: " + source + "\0");
        }

        var gps = metadata.Gps;
        var count = original.Count + values.Count + (gps.HasValue ? 1 : 0);
        var dataOffset = directoryOffset + (uint)(DirectoryOverhead + count * EntrySize);
        var gpsOffset = dataOffset + (uint)values.Values.Sum(value => value.Length + (value.Length & 1));
        using var entries = new MemoryStream();
        using var entryWriter = new BinaryWriter(entries);
        foreach (var (tag, value) in values)
        {
            WriteEntry(entryWriter, tag, 2, (uint)value.Length, dataOffset);
            dataOffset += (uint)(value.Length + (value.Length & 1));
        }
        if (gps.HasValue)
        {
            WriteEntry(entryWriter, 0x8825, 4, 1, gpsOffset);
        }
        var extra = entries.ToArray();
        for (var index = 0; index < extra.Length; index += EntrySize)
        {
            original.Add(extra.AsSpan(index, EntrySize).ToArray());
        }

        writer.Write((ushort)count);
        foreach (var entry in original.OrderBy(entry => BinaryPrimitives.ReadUInt16LittleEndian(entry)))
        {
            writer.Write(entry);
        }
        writer.Write(next);
        foreach (var value in values.Values)
        {
            writer.Write(value);
            if ((value.Length & 1) != 0)
            {
                writer.Write((byte)0);
            }
        }

        if (gps is { } point)
        {
            var rationalOffset = gpsOffset + DirectoryOverhead + 5 * EntrySize;
            writer.Write((ushort)5);
            WriteEntry(writer, 0, 1, 4, 0x00000302); // GPS version 2.3.0.0
            WriteEntry(writer, 1, 2, 2, point.Latitude < 0 ? 'S' : 'N');
            WriteEntry(writer, 2, 5, 3, rationalOffset);
            WriteEntry(writer, 3, 2, 2, point.Longitude < 0 ? 'W' : 'E');
            WriteEntry(writer, 4, 5, 3, rationalOffset + 24);
            writer.Write(0u);
            WriteCoordinate(writer, point.Latitude);
            WriteCoordinate(writer, point.Longitude);
        }
    }

    private static void WritePng(Stream destination, ReadOnlySpan<byte> image, ReadOnlySpan<byte> exif)
    {
        const int afterImageHeader = 33;
        destination.Write(image[..afterImageHeader]);
        Span<byte> chunk = stackalloc byte[8];
        BinaryPrimitives.WriteInt32BigEndian(chunk, exif.Length);
        "eXIf"u8.CopyTo(chunk[4..]);
        destination.Write(chunk);
        destination.Write(exif);

        // PNG uses the IEEE CRC-32 over the chunk type and payload.
        uint crc = uint.MaxValue;
        foreach (var bytes in new[] { "eXIf"u8.ToArray(), exif.ToArray() })
        {
            foreach (var value in bytes)
            {
                crc ^= value;
                for (var bit = 0; bit < 8; bit++)
                {
                    crc = (crc >> 1) ^ ((crc & 1) != 0 ? 0xedb88320u : 0);
                }
            }
        }
        BinaryPrimitives.WriteUInt32BigEndian(chunk, ~crc);
        destination.Write(chunk[..4]);
        destination.Write(image[afterImageHeader..]);
    }

    private static void WriteWebP(Stream destination, ReadOnlySpan<byte> image, ReadOnlySpan<byte> exif, Size size)
    {
        var extended = image.Slice(12, 4).SequenceEqual("VP8X"u8);
        using var writer = new BinaryWriter(destination, Encoding.ASCII, leaveOpen: true);
        writer.Write("RIFF"u8);
        writer.Write(checked((uint)(image.Length - 8 + (extended ? 0 : 18) + 8 + exif.Length + (exif.Length & 1))));
        writer.Write("WEBP"u8);
        if (extended)
        {
            writer.Write(image.Slice(12, 8));
            writer.Write((byte)(image[20] | 0x08));
            writer.Write(image[21..]);
        }
        else
        {
            writer.Write("VP8X"u8);
            writer.Write(10u);
            var hasAlpha = image.Slice(12, 4).SequenceEqual("VP8L"u8) && (image[24] & 0x10) != 0;
            writer.Write(hasAlpha ? 0x18u : 0x08u);
            WriteUInt24(writer, size.Width - 1);
            WriteUInt24(writer, size.Height - 1);
            writer.Write(image[12..]);
        }
        writer.Write("EXIF"u8);
        writer.Write((uint)exif.Length);
        writer.Write(exif);
        if ((exif.Length & 1) != 0)
        {
            writer.Write((byte)0);
        }
    }

    private static void WriteUInt24(BinaryWriter writer, int value)
    {
        writer.Write((ushort)value);
        writer.Write((byte)(value >> 16));
    }

    private static void WriteEntry(BinaryWriter writer, ushort tag, ushort type, uint count, uint value)
    {
        writer.Write(tag);
        writer.Write(type);
        writer.Write(count);
        writer.Write(value);
    }

    private static void WriteCoordinate(BinaryWriter writer, double coordinate)
    {
        var degrees = Math.Abs(coordinate);
        var minutes = (degrees - Math.Floor(degrees)) * 60;
        var seconds = (minutes - Math.Floor(minutes)) * 60;
        writer.Write((uint)degrees);
        writer.Write(1u);
        writer.Write((uint)minutes);
        writer.Write(1u);
        writer.Write((uint)Math.Round(seconds * 1_000_000));
        writer.Write(1_000_000u);
    }
}
