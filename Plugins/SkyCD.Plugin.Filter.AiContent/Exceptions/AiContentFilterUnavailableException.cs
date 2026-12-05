using System;

namespace SkyCD.Plugin.Filter.AiContent.Exceptions;

/// <summary>Raised when no AI text backend is available to evaluate the filter prompt.</summary>
public sealed class AiContentFilterUnavailableException : Exception
{
    public AiContentFilterUnavailableException(string detail)
        : base($"No AI backend is available for content filtering: {detail}")
    {
    }
}
