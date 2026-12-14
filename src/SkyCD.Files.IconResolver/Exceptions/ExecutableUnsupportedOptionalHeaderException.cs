namespace SkyCD.Files.IconResolver.Exceptions;

public sealed class ExecutableUnsupportedOptionalHeaderException()
    : ExecutableReadException("the optional header is not supported");
