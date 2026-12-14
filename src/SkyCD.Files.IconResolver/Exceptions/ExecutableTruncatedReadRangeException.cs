namespace SkyCD.Files.IconResolver.Exceptions;

public sealed class ExecutableTruncatedReadRangeException()
    : ExecutableReadException("the source ended before the requested range");
