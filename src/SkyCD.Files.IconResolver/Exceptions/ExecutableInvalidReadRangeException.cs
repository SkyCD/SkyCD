namespace SkyCD.Files.IconResolver.Exceptions;

public sealed class ExecutableInvalidReadRangeException()
    : ExecutableReadException("the requested range lies outside the readable image");
