using System;

namespace SkyCD.Presentation.Exceptions;

public sealed class InvalidLiveSourceRegistrationException : InvalidOperationException
{
    public InvalidLiveSourceRegistrationException()
        : base("The live source registration is no longer valid for this catalog folder.")
    {
    }
}
