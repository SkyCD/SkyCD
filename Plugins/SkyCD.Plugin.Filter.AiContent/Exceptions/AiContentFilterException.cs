using System;

namespace SkyCD.Plugin.Filter.AiContent.Exceptions;

/// <summary>Raised when the AI content filter cannot evaluate a file and must fail open.</summary>
public sealed class AiContentFilterException : Exception
{
    public AiContentFilterException(string detail)
        : base($"The AI content filter could not evaluate the file: {detail}")
    {
    }

    public AiContentFilterException(string detail, Exception innerException)
        : base($"The AI content filter could not evaluate the file: {detail}", innerException)
    {
    }
}
