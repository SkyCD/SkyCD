using System;
using System.Collections.Generic;
using System.Linq;
using SkyCD.Documents;

namespace SkyCD.Presentation.MediaCache;

public static class MediaEntryMetadataProjection
{
    public static IReadOnlyList<MediaMetadataFieldView> Project(CatalogDocument entry)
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
