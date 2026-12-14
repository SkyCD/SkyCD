namespace SkyCD.Files.IconResolver.Exceptions;

public sealed class ExecutableInvalidSectionTableException()
    : ExecutableReadException("the section table is not plausible");
