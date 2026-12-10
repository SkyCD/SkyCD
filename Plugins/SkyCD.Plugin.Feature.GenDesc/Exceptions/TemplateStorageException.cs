using System;

namespace SkyCD.Plugin.Feature.GenDesc.Exceptions;

/// <summary>Raised when a template file cannot be read, written or named safely.</summary>
public sealed class TemplateStorageException : Exception
{
    public TemplateStorageException(string detail)
        : base($"Template storage error: {detail}.")
    {
        Detail = detail;
    }

    internal TemplateStorageException(string detail, string key, params object[] arguments)
        : this(detail)
    {
        Translation = new TemplateFailureTranslation(key, arguments);
    }

    internal TemplateFailureTranslation? Translation { get; }

    public string Detail { get; }
}
