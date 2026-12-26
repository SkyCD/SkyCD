using System;

namespace SkyCD.Presentation.MediaCache;

/// <summary>A catalog property projected for display.</summary>
public sealed record MediaMetadataFieldView(string Key, object Value)
{
    public MetadataValueType? Type => Value switch
    {
        bool => MetadataValueType.Boolean,
        DateTimeOffset => MetadataValueType.Timestamp,
        long or int => MetadataValueType.Integer,
        double or float or decimal => MetadataValueType.Number,
        string => MetadataValueType.Text,
        _ => null
    };
}
