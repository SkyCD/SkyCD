using System;

namespace SkyCD.Plugin.Runtime.Exceptions;

public sealed class FileFormatReadFailedException(string? error, Exception? innerException = null)
    : InvalidOperationException(error ?? "Read operation failed.", innerException);