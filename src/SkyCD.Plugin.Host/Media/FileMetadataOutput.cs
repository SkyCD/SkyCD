using System.Collections.Generic;

namespace SkyCD.Plugin.Host.Media;

/// <summary>A host snapshot of a file gatherer's declared properties and selection settings.</summary>
public sealed record FileMetadataOutput(string SchemaId, int SchemaVersion, IReadOnlyList<string> PropertyKeys,
    IReadOnlyDictionary<string, string>? Units = null)
{
    public IReadOnlyList<string> Extensions { get; init; } = [];
    public IReadOnlyList<string> ContentTypes { get; init; } = [];
    public int Priority { get; init; }
    public bool IsOptIn { get; init; }
}
