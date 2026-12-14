namespace SkyCD.Files.IconResolver.Exceptions;

public sealed class ExecutableInvalidPeHeaderOffsetException()
    : ExecutableReadException("the PE header offset lies outside the file");
