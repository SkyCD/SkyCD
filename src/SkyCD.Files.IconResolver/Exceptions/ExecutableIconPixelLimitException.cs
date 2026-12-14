namespace SkyCD.Files.IconResolver.Exceptions;

public sealed class ExecutableIconPixelLimitException()
    : ExecutableIconException("the icon image exceeds the allowed pixel count");
