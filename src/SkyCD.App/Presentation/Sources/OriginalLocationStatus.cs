namespace SkyCD.Presentation.Sources;

/// <summary>Outcome of trying to open a cataloged entry at its recorded or alternate source.</summary>
public enum OriginalLocationStatus
{
    Opened,
    Missing,
    NoSourcePath,
    AccessDenied,
    Failed
}
