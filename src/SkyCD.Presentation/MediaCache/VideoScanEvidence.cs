using KnownPropertyKeys = SkyCD.SDK.Capabilities.Properties.KnownPropertyKeys;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Xml;
using SkyCD.Documents.Collections;

namespace SkyCD.Presentation.MediaCache;

internal static class VideoScanEvidence
{
    internal static void Capture(string path, long expectedLength, PropertiesCollection properties)
    {
        try
        {
            using var file = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (file.Length != expectedLength) return;

            Span<byte> header = stackalloc byte[16];
            var count = file.ReadAtLeast(header, header.Length, throwOnEndOfStream: false);
            var extensionType = FileMimeTypeResolver.FromExtension(Path.GetExtension(path));
            var contentType = Detect(header[..count]) ?? extensionType;
            if (contentType is null) return;

            properties[KnownPropertyKeys.MimeType] = contentType;
            if (!contentType.StartsWith("video/", StringComparison.Ordinal)) return;
            CaptureSidecar(path, properties);
        }
        catch (IOException)
        {
            // Evidence is optional for a file that cannot be read during the scan.
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private static void CaptureSidecar(string path, PropertiesCollection properties)
    {
        var sidecar = FileMimeTypeResolver.FromExtension(Path.GetExtension(path)) is null
            ? path + ".nfo"
            : Path.ChangeExtension(path, ".nfo");
        if (string.Equals(sidecar, path, StringComparison.OrdinalIgnoreCase) || !File.Exists(sidecar)) return;

        try
        {
            var ids = new Dictionary<string, int?>(StringComparer.Ordinal);
            using var reader = XmlReader.Create(sidecar, new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                MaxCharactersInDocument = 128 * 1024
            });
            while (reader.Read())
            {
                if (reader.NodeType != XmlNodeType.Element || reader.Name != "uniqueid") continue;
                var key = reader.GetAttribute("type")?.ToLowerInvariant() switch
                {
                    "imdb" => "ImdbId",
                    "anidb" => "AniDbId",
                    "ann" or "animenewsnetwork" => "AnimeNewsNetworkId",
                    _ => null
                };
                if (key is null || !reader.Read() || reader.NodeType != XmlNodeType.Text) continue;
                var value = reader.Value.Trim();
                var numeric = key == "ImdbId" && value.StartsWith("tt", StringComparison.Ordinal) ? value[2..] : value;
                if (int.TryParse(numeric, NumberStyles.None, CultureInfo.InvariantCulture, out var id) && id > 0)
                {
                    ids[key] = ids.TryGetValue(key, out var previous) && previous != id ? null : id;
                }
            }
            foreach (var (key, id) in ids)
            {
                if (id is not null) properties["Scanned" + key] = id.Value.ToString(CultureInfo.InvariantCulture);
            }
        }
        catch (XmlException)
        {
            // Many .nfo files contain plain text instead of XML metadata.
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private static string? Detect(ReadOnlySpan<byte> header)
    {
        if (header.StartsWith("%PDF-"u8)) return "application/pdf";
        if (MediaPreviewFormat.Detect(header) is { } imageType) return imageType;
        if (header.StartsWith("fLaC"u8)) return "audio/flac";
        if (header.Length < 12) return null;
        if (header.StartsWith("RIFF"u8))
        {
            if (header[8..].StartsWith("AVI "u8)) return "video/x-msvideo";
            if (header[8..].StartsWith("WAVE"u8)) return "audio/wav";
        }

        if (header[4..].StartsWith("ftyp"u8))
        {
            if (header[8..].StartsWith("M4A "u8) || header[8..].StartsWith("M4B "u8)) return "audio/mp4";
            if (header[8..].StartsWith("M4V "u8)) return "video/mp4";
        }

        // Generic ISO media and EBML headers do not identify the track types.
        return null;
    }
}
