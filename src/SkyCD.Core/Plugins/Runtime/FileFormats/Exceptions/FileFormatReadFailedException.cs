using System;

namespace SkyCD.Core.Plugins.Runtime.FileFormats.Exceptions;

public sealed class FileFormatReadFailedException(string? error, Exception? innerException = null)
    : InvalidOperationException(error ?? "Read operation failed.", innerException);