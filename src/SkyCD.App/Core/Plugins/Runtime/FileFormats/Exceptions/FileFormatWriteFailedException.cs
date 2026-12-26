using System;

namespace SkyCD.Core.Plugins.Runtime.FileFormats.Exceptions;

public sealed class FileFormatWriteFailedException(string? error)
    : InvalidOperationException(error ?? "Write operation failed.");