using System;

namespace SkyCD.Presentation.Exceptions;

public sealed class InvalidThanksCatalogException : InvalidOperationException
{
    public InvalidThanksCatalogException() : base("The About dialog thanks catalog is missing or malformed.") { }
}
