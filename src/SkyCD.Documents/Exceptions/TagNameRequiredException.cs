using System;

namespace SkyCD.Documents.Exceptions;

public sealed class TagNameRequiredException()
    : ArgumentException("A tag name is required.")
{
}
