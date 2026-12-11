using System;

namespace SkyCD.Presentation.Exceptions;

public sealed class InvalidCatalogMediaTokenException : InvalidOperationException
{
    public InvalidCatalogMediaTokenException()
        : base("The live source token does not authorize changes to the current catalog folder.")
    {
    }
}
