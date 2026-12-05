using System;

namespace SkyCD.Plugin.Filter.AiContent.Exceptions;

/// <summary>Raised when an embedded AI content filter localization catalog cannot be served.</summary>
public sealed class AiContentFilterLocalizationException : Exception
{
    public AiContentFilterLocalizationException(string detail)
        : base($"AI content filter localization error: {detail}.")
    {
    }
}
