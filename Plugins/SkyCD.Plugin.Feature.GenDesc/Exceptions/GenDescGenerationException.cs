using System;

namespace SkyCD.Plugin.Feature.GenDesc.Exceptions;

/// <summary>
/// Raised when a generation pass cannot produce an output even though the template is valid, for example
/// when no template covers the kind or the selected template renders empty.
/// </summary>
public sealed class GenDescGenerationException : Exception
{
    public GenDescGenerationException(string reason) : this(reason, innerException: null)
    {
    }

    private GenDescGenerationException(string reason, Exception? innerException)
        : base($"GenDesc could not generate output: {reason}.", innerException)
    {
        Reason = reason;
    }

    internal GenDescGenerationException(string reason, string key, params object[] arguments)
        : this(reason)
    {
        Translation = new TemplateFailureTranslation(key, arguments);
    }

    internal GenDescGenerationException(InvalidOperationException providerFailure)
        : this("the translation provider did not complete the request", providerFailure)
    {
        Translation = new TemplateFailureTranslation("translation_failed", []);
    }

    internal TemplateFailureTranslation? Translation { get; }

    public string Reason { get; }
}
