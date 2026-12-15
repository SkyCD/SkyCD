using System.Collections.Generic;
using SkyCD.UI.Controls.Preview;

namespace SkyCD.Presentation.MediaCache;

/// <summary>The saved properties and image shown for one catalog entry.</summary>
public sealed record EntryPreviewSnapshot
{
    public static EntryPreviewSnapshot NoSelection { get; } = new()
    {
        State = MediaPreviewState.NoSelection
    };

    public string EntryId { get; init; } = string.Empty;

    public MediaPreviewState State { get; init; } = MediaPreviewState.Unavailable;

    public string? ImageId { get; init; }

    public string? ImageContentType { get; init; }

    internal byte[]? ImageBytes { get; init; }

    public IReadOnlyList<MediaMetadataFieldView> Fields { get; init; } = [];

    public bool HasPayload => ImageBytes is not null;

    public bool HasFields => Fields.Count > 0;
}
