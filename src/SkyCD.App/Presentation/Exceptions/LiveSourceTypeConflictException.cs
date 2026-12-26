using System;

namespace SkyCD.Presentation.Exceptions;

public sealed class LiveSourceTypeConflictException(string sourceType)
    : InvalidOperationException($"More than one live source supports folder type '{sourceType}'.")
{
}
