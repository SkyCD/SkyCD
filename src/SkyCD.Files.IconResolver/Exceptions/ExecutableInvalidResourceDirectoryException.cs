namespace SkyCD.Files.IconResolver.Exceptions;

public sealed class ExecutableInvalidResourceDirectoryException()
    : ExecutableReadException("a resource directory does not fit in the image");
