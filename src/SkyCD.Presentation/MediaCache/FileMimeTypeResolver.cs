using KnownPropertyKeys = SkyCD.SDK.Properties.KnownPropertyKeys;
using System;
using System.IO;
using SkyCD.Database.CouchbaseLite;
using SkyCD.Documents;
using SkyCD.Documents.Enum;
using SkyCD.Documents.Repository;
using SkyCD.Plugin.Host.Media;

namespace SkyCD.Presentation.MediaCache;

/// <summary>
/// Detects MIME types from local file headers during a scan and resolves catalog entries
/// from the stored MIME type or the file extension.
/// </summary>
public static class FileMimeTypeResolver
{
    /// <summary>
    /// Resolves the MIME type from the stored property or the entry extension.
    /// </summary>
    public static string? Resolve(CatalogDocument entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var contentType = MediaMimeType.Normalize(ReadContentType(entry)?.ToString());
        if (!MediaMimeType.IsGeneric(contentType))
        {
            return contentType;
        }

        return FromExtension(Path.GetExtension(entry.Name)) ??
               (string.IsNullOrWhiteSpace(contentType) ? null : contentType);
    }

    internal static string? DetectFromFile(string path, long expectedLength)
    {
        try
        {
            using var file = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (file.Length != expectedLength)
            {
                return null;
            }

            Span<byte> header = stackalloc byte[16];
            var count = file.ReadAtLeast(header, header.Length, throwOnEndOfStream: false);
            return DetectSignature(header[..count]);
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static string? DetectSignature(ReadOnlySpan<byte> header)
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

    internal static void SaveResolvedType(CatalogDocumentRepository repository, CatalogDocument entry, string? mimeType)
    {
        if (mimeType is null || entry.Type != CatalogDocumentType.File || HasResolvedType(entry, mimeType))
        {
            return;
        }

        DatabaseGate.Run(repository.Collection.Database, () =>
        {
            var current = repository.Get(entry.Id);
            if (current is null || current.Type != CatalogDocumentType.File || current.Name != entry.Name ||
                !Equals(ReadContentType(current), ReadContentType(entry)) || HasResolvedType(current, mimeType))
            {
                return;
            }

            current.Properties[KnownPropertyKeys.MimeType] = mimeType;
            repository.Save(current.Id, current);
        });
    }

    private static object? ReadContentType(CatalogDocument entry) =>
        entry.Properties.TryGetValue(KnownPropertyKeys.MimeType, out var value) ? value : null;

    private static bool HasResolvedType(CatalogDocument entry, string mimeType) =>
        entry.Properties.TryGetValue(KnownPropertyKeys.MimeType, out var saved) && Equals(saved, mimeType);

    /// <summary>Resolves the MIME type registered for a file extension (with or without a leading dot).</summary>
    public static string? FromExtension(string? extension)
    {
        if (string.IsNullOrWhiteSpace(extension))
        {
            return null;
        }

        return MimeTypeRegistry.ResolveBundledExtension(extension);
    }
}
