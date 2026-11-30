using System;

namespace SkyCD.Plugin.Feature.GoogleTranslation.Exceptions;

internal sealed class GoogleTranslationException(string reason, Exception? inner = null)
    : InvalidOperationException($"Google Translation failed: {reason}", inner);
