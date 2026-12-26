namespace SkyCD.Presentation.Sources;

/// <summary>One fully resolved path the entry's relative path produced under a source root.</summary>
public sealed record OriginalLocationCandidate(string FullPath, string? SourcePath, bool IsOriginal);
