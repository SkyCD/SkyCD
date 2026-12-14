namespace SkyCD.Files.IconResolver.Exceptions;

public sealed class ExecutableUnsupportedResourceImageException()
    : ExecutableIconException("the icon resource is not a supported bitmap or PNG");
