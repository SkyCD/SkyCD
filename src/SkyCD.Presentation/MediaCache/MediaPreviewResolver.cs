using System.Collections.Generic;
using SkyCD.Documents;
using SkyCD.UI.Controls.Preview;

namespace SkyCD.Presentation.MediaCache;

/// <summary>Reads the saved metadata and thumbnail from the catalog document.</summary>
public sealed class MediaPreviewResolver(MediaPreviewDisplayPolicy? policy = null)
{
    public MediaPreviewDisplayPolicy Policy { get; } = policy ?? new();

    public EntryPreviewSnapshot Resolve(CatalogDocument? entry)
    {
        if (entry is null || string.IsNullOrWhiteSpace(entry.Id)) return EntryPreviewSnapshot.NoSelection;

        var fields = MediaEntryMetadataProjection.Project(entry);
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
        if (image.Bytes.LongLength > Policy.MaxDecodedArtifactBytes)
        {
            return new EntryPreviewSnapshot { EntryId = entry.Id, State = MediaPreviewState.TooLarge, Fields = fields };
        }

        return new EntryPreviewSnapshot
        {
            EntryId = entry.Id,
            State = MediaPreviewState.Ready,
            ImageId = MediaContentHash.Sha256Hex(image.Bytes),
            ImageContentType = image.ContentType,
            ImageBytes = image.Bytes,
            Fields = fields
        };
    }
}
