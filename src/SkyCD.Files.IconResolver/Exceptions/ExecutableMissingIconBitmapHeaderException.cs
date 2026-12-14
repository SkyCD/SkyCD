namespace SkyCD.Files.IconResolver.Exceptions;

public sealed class ExecutableMissingIconBitmapHeaderException()
    : ExecutableIconException("the icon resource has no recognizable bitmap header");
