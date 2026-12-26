using System;

namespace SkyCD.Presentation.Exceptions;

public sealed class InvalidCatalogItemStreamException : InvalidOperationException
{
    public InvalidCatalogItemStreamException()
        : base("The catalog item stream contains an invalid entry, duplicate ID, or invalid folder hierarchy.")
    {
    }
}
