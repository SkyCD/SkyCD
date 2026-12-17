using System;

namespace SkyCD.Documents.Exceptions;

public sealed class LocationNameRequiredException()
    : ArgumentException("A location name is required.")
{
}
