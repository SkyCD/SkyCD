namespace SkyCD.Files.IconResolver.Exceptions;

public sealed class ExecutableUnsupportedIconBitDepthException(int bitCount)
    : ExecutableIconException($"the icon bitmap uses {bitCount} bits per pixel");
