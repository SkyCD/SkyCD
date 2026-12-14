namespace SkyCD.Files.IconResolver.Exceptions;

public sealed class ExecutableUnsupportedImageEncodingException()
    : ExecutableIconException("the image is neither a PNG nor a JPEG");
