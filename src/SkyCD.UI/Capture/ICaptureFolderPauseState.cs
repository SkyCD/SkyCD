namespace SkyCD.UI.Capture;

/// <summary>Reads the pause state of a capture folder in the active catalog.</summary>
public interface ICaptureFolderPauseState
{
    bool IsCapturePaused(string sourceId, string folder, string? parentId);
}
