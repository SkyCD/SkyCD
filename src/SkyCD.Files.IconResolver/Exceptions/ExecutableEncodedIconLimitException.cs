namespace SkyCD.Files.IconResolver.Exceptions;

public sealed class ExecutableEncodedIconLimitException(int bytes, int maximumBytes)
    : ExecutableIconException($"the encoded icon is {bytes} bytes, above the {maximumBytes} byte bound");
