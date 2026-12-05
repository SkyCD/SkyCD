using System.Collections.Generic;
using SkyCD.Documents;

namespace SkyCD.Presentation.Sources;

/// <summary>
/// A cataloged entry together with the volume root it was scanned from and every path its relative
/// location resolves to. The entry itself is never modified by resolution.
/// </summary>
public sealed record OriginalLocationTarget(
    CatalogDocument Entry,
    CatalogDocument Root,
    string? OriginalSourcePath,
    string? RelativePath,
    IReadOnlyList<OriginalLocationCandidate> Candidates);
