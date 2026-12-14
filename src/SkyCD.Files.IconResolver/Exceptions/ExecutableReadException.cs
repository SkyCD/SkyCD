using System;

namespace SkyCD.Files.IconResolver.Exceptions;

/// <summary>
/// Exception thrown when a source claims to be an executable but cannot be read as one.
/// </summary>
/// <remarks>
/// A malformed, truncated or unsupported image is reported through this type so the plugin can answer with
/// "no metadata" instead of failing the whole indexing pass. Limits and cancellation use their own types and
/// are never wrapped into this one.
/// </remarks>
public abstract class ExecutableReadException : Exception
{
    private const string PredefinedMessage = "The executable file could not be read.";

    protected ExecutableReadException()
        : base(PredefinedMessage)
    {
    }

    protected ExecutableReadException(string details)
        : base($"{PredefinedMessage} Details: {details}")
    {
    }

    protected ExecutableReadException(string details, Exception innerException)
        : base($"{PredefinedMessage} Details: {details}", innerException)
    {
    }
}
