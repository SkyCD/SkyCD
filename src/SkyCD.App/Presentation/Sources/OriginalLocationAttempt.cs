namespace SkyCD.Presentation.Sources;

/// <summary>Result of an open attempt, including the resolved paths so the host can explain a miss.</summary>
public sealed record OriginalLocationAttempt(
    OriginalLocationStatus Status,
    OriginalLocationTarget Target,
    string? OpenedPath,
    string? ErrorMessage);
