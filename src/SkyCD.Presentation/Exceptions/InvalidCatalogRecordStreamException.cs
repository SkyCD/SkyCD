using System;

namespace SkyCD.Presentation.Exceptions;

public sealed class InvalidCatalogRecordStreamException : InvalidOperationException
{
    public InvalidCatalogRecordStreamException()
        : base("The catalog record stream contains an invalid entry, duplicate ID, or invalid folder hierarchy.")
    {
    }
}
