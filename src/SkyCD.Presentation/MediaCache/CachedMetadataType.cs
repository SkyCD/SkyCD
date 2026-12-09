namespace SkyCD.Presentation.MediaCache;

/// <summary>Scalar payload type stored in the media cache. Numeric values are part of the cache format.</summary>
public enum CachedMetadataType
{
    Text = 0,
    Integer = 1,
    Number = 2,
    Boolean = 3,
    Timestamp = 4
}
