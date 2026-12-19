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
/// Resolves catalog entries from the stored MIME type or the file extension.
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
