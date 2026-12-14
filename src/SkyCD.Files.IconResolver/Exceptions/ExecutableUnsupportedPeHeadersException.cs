using System;

namespace SkyCD.Files.IconResolver.Exceptions;

public sealed class ExecutableUnsupportedPeHeadersException(Exception innerException)
    : ExecutableReadException("the PE headers are not supported", innerException);
