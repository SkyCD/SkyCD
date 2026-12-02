using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using SkyCD.FileFormats;
using SkyCD.Plugin.EncodingProfiles;
using SkyCD.Plugin.FileFormat.LegacySkyCD.Exceptions;
using SkyCD.Plugin.FileFormat.LegacySkyCD.Models;

namespace SkyCD.Plugin.FileFormat.LegacySkyCD.Parsing;

internal static class LegacyScdBinaryReader
{
    // VB6 skyFileProperties follows a String * 127 header. Binary-mode Put writes
    // fixed strings as ANSI bytes, Date/Double as eight bytes, and each tree node
    // as three UInt16-length-prefixed ANSI strings (Parent, Key, Text).
    private const int RecordsOffset = 127 + 5392;
    private const int CountOffset = 127 + 128 + 128 + 8;
    private static readonly Encoding Ansi = LegacyEncoding.Windows1252;

    public static LegacyScdCatalog Read(Stream source, CancellationToken cancellationToken)
    {
        if (source.Length < RecordsOffset)
            throw new InvalidLegacyScdBinaryException("truncated header");

        using var reader = new BinaryReader(source, Ansi, leaveOpen: true);
        source.Position = CountOffset;
        var count = reader.ReadDouble();
        if (!double.IsFinite(count) || count < 0 || count > int.MaxValue || count != Math.Truncate(count) ||
            count > (source.Length - RecordsOffset) / 6)
            throw new InvalidLegacyScdBinaryException("invalid node count");

        source.Position = RecordsOffset;
        var nodes = new Dictionary<string, LegacyScdBinaryNode>(StringComparer.Ordinal);
        for (var i = 0; i < (int)count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var parent = ReadString(reader);
            var key = ReadString(reader);
            var text = ReadString(reader);
            if (key.Length == 0 || text.Length == 0 || !nodes.TryAdd(key, new LegacyScdBinaryNode(parent, key, text)))
                throw new InvalidLegacyScdBinaryException("empty or duplicate node");
        }

        var catalog = new LegacyScdCatalog();
        foreach (var (_, entry, _) in LegacyScdBinaryPaths.DecodeNodes(nodes, cancellationToken))
        {
            catalog.Entries.Add(new LegacyScdEntry
            {
                Path = entry.Path,
                SizeBytes = entry.SizeBytes,
                IsDirectory = entry.IsDirectory
            });
        }

        return catalog;
    }

    private static string ReadString(BinaryReader reader)
    {
        if (reader.BaseStream.Length - reader.BaseStream.Position < 2)
            throw new InvalidLegacyScdBinaryException("truncated string length");
        var length = reader.ReadUInt16();
        if (length > reader.BaseStream.Length - reader.BaseStream.Position)
            throw new InvalidLegacyScdBinaryException("truncated string");
        var value = Ansi.GetString(reader.ReadBytes(length));
        if (value.Contains('\0')) throw new InvalidLegacyScdBinaryException("null character in node");
        return value;
    }

}
