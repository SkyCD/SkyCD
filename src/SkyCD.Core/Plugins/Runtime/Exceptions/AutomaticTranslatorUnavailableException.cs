using System;

namespace SkyCD.Plugin.Runtime.Exceptions;

/// <summary>The selected automatic translator is no longer configured and available.</summary>
public sealed class AutomaticTranslatorUnavailableException(string serviceId)
    : InvalidOperationException($"Automatic translator '{serviceId}' is unavailable.");
