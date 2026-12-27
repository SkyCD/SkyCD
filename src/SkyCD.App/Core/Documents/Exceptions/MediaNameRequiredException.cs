using System;

namespace SkyCD.Documents.Exceptions;

public sealed class MediaNameRequiredException : ArgumentException
{
    public MediaNameRequiredException()
        : base("A media name is required.")
    {
    }
}
