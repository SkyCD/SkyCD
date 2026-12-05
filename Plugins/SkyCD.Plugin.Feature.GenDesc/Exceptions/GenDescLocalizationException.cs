using System;

namespace SkyCD.Plugin.Feature.GenDesc.Exceptions;

/// <summary>Raised when an embedded GenDesc localization catalog cannot be served.</summary>
public sealed class GenDescLocalizationException : Exception
{
    public GenDescLocalizationException(string detail)
        : base($"GenDesc localization error: {detail}.")
    {
    }
}
