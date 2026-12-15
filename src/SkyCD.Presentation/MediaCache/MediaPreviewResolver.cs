using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using SkyCD.Documents;
using SkyCD.UI.Controls.Preview;

namespace SkyCD.Presentation.MediaCache;

/// <summary>Reads the saved metadata and thumbnail from the catalog document.</summary>
public sealed class MediaPreviewResolver(MediaPreviewDisplayPolicy? policy = null)
{
    private readonly MediaPreviewDisplayPolicy displayPolicy = policy ?? new();

    public EntryPreviewSnapshot Resolve(CatalogDocument? entry)
    {
        if (entry is null || string.IsNullOrWhiteSpace(entry.Id)) return EntryPreviewSnapshot.NoSelection;

        var fields = ProjectFields(entry);
        return ResolveImage(entry, fields, preferCover: true) ?? new EntryPreviewSnapshot
        {
            EntryId = entry.Id,
            State = fields.Count > 0 ? MediaPreviewState.Ready : MediaPreviewState.Unavailable,
            Fields = fields
        };
    }

    public EntryPreviewSnapshot? ResolveThumbnail(CatalogDocument entry) =>
        ResolveImage(entry, [], preferCover: false) is { HasPayload: true } image ? image : null;

    private EntryPreviewSnapshot? ResolveImage(
        CatalogDocument entry, IReadOnlyList<MediaMetadataFieldView> fields, bool preferCover)
    {
        if (CatalogMetadataProperties.ReadImage(entry.Properties, preferCover) is not { } image) return null;
        if (image.Bytes.LongLength > displayPolicy.MaxDecodedArtifactBytes)
        {
            return new EntryPreviewSnapshot { EntryId = entry.Id, State = MediaPreviewState.TooLarge, Fields = fields };
        }

        return new EntryPreviewSnapshot
        {
            EntryId = entry.Id,
            State = MediaPreviewState.Ready,
            ImageId = Convert.ToHexStringLower(SHA256.HashData(image.Bytes)),
            ImageContentType = image.ContentType,
            ImageBytes = image.Bytes,
            Fields = fields
        };
    }

    private static IReadOnlyList<MediaMetadataFieldView> ProjectFields(CatalogDocument entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var fields = entry.Properties.Where(pair => CatalogMetadataProperties.IsSearchableProperty(pair.Key, pair.Value))
            .Select(pair => new MediaMetadataFieldView(pair.Key, pair.Value!)).ToList();
        if (!string.IsNullOrWhiteSpace(entry.Status))
        {
            fields.Add(new MediaMetadataFieldView(nameof(CatalogDocument.Status), entry.Status));
        }

        return fields;
    }
}
