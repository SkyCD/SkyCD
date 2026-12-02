using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using SkyCD.FileFormats;
using SkyCD.Plugin.EncodingProfiles;
using SkyCD.Plugin.FileFormat.LegacySkyCD.Exceptions;
using SkyCD.Plugin.FileFormat.LegacySkyCD.Models;

namespace SkyCD.Plugin.FileFormat.LegacySkyCD.Export;

internal static class LegacyScdBinaryWriter
{
    // skyFileProperties from release_XX/modTypes.bas. VB6 Put persists fixed String fields
    // as ANSI bytes and Date/Double values as eight-byte OLE Automation doubles.
    private const int HeaderLength = 127;
    private const int FixedPropertiesLength = 5392;
    private static readonly Encoding Ansi = LegacyEncoding.Windows1252;

    public static void Write(Stream target, LegacyScdCatalog catalog, IProgress<int>? progress,
        CancellationToken cancellationToken)
    {
        var nodes = LegacyScdBinaryPaths.BuildNodes(catalog.Entries.Select(entry => (entry.Path, entry.SizeBytes)),
            cancellationToken);
        using var writer = new BinaryWriter(target, Ansi, leaveOpen: true);
        WriteFixed(writer, "# SkyCD File\r\n", HeaderLength);
        WriteFixed(writer, "3.0 release", 128);
        WriteFixed(writer, "SkyCD", 128);
        writer.Write(DateTime.Now.ToOADate());
        writer.Write((double)nodes.Count);
        WriteFixed(writer, string.Empty, 128);
        WriteFixed(writer, string.Empty, 128);
        WriteFixed(writer, string.Empty, 256);
        WriteFixed(writer, string.Empty, 512);
        WriteFixed(writer, "Exported by SkyCD. Text not representable in Windows-1252 is replaced with '?'.", 4096);

        for (var index = 0; index < nodes.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var node = nodes[index];
            WriteString(writer, node.Parent);
            WriteString(writer, node.Key);
            WriteString(writer, node.Text);
            progress?.Report((int)((index + 1d) / Math.Max(nodes.Count, 1) * 100d));
        }

        progress?.Report(100);
    }

    private static void WriteFixed(BinaryWriter writer, string value, int length)
    {
        var bytes = Ansi.GetBytes(value);
        if (bytes.Length > length)
        {
            throw new InvalidLegacyScdBinaryException($"fixed field exceeds its {length}-byte VB6 limit");
        }

        writer.Write(bytes);
        writer.Write(Enumerable.Repeat((byte)' ', length - bytes.Length).ToArray());
    }

    private static void WriteString(BinaryWriter writer, string value)
    {
        var bytes = Ansi.GetBytes(value);
        if (bytes.Length > ushort.MaxValue)
        {
            throw new InvalidLegacyScdBinaryException("node field exceeds the VB6 string limit");
        }

        writer.Write((ushort)bytes.Length);
        writer.Write(bytes);
    }

}
