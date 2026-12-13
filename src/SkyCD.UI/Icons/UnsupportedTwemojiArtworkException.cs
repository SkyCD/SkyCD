using System;

namespace SkyCD.UI.Icons;

/// <summary>
/// A Twemoji asset the solid-fill renderer cannot paint.
/// </summary>
public sealed class UnsupportedTwemojiArtworkException(string iconName, string reason)
    : InvalidOperationException($"Twemoji icon '{iconName}' is not solid-filled artwork: {reason}.");
