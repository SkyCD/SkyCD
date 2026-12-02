using System;

namespace SkyCD.UI.Configuration;

/// <summary>Lets a Locations page apply its validated edits to the catalog it opened with.</summary>
public interface ILocationEditBatch
{
    /// <summary>Captures the open catalog and returns a callback that applies edits atomically.</summary>
    Action<Action> CaptureLocationEditBatch();
}
