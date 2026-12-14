namespace SkyCD.Files.IconResolver.Exceptions;

public sealed class ExecutableMissingIconPngException()
    : ExecutableIconException("the encoded icon PNG is not available");
