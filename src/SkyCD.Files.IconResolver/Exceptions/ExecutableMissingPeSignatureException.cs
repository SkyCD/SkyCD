namespace SkyCD.Files.IconResolver.Exceptions;

public sealed class ExecutableMissingPeSignatureException()
    : ExecutableReadException("the PE header signature is missing");
