using System;

namespace SkyCD.UI.Controls.Lists;

/// <summary>
/// Reentrancy guard for selection synchronization. Selection notifications raised by a
/// synchronization pass are ignored, so a programmatic update does not echo back as a user change.
/// </summary>
internal sealed class SelectionSyncGuard
{
    private bool isUpdating;

    /// <summary>
    /// Runs <paramref name="update"/> unless a synchronization pass is already in progress.
    /// </summary>
    /// <returns>Whether <paramref name="update"/> ran.</returns>
    public bool TryRun(Action update)
    {
        if (isUpdating)
        {
            return false;
        }

        isUpdating = true;
        try
        {
            update();
        }
        finally
        {
            isUpdating = false;
        }

        return true;
    }
}
