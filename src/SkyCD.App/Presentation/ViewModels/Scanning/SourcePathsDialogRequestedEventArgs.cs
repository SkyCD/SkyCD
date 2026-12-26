using System;
using System.Collections.Generic;

namespace SkyCD.Presentation.ViewModels;

public sealed class SourcePathsDialogRequestedEventArgs : EventArgs
{
    public required SourcePathsDialogViewModel Dialog { get; init; }

    /// <summary>Receives the dialog decision and the alternate roots to persist before the open is retried.</summary>
    public required Action<bool, IReadOnlyList<string>> Complete { get; init; }
}
