using System;

namespace SkyCD.Core.Plugins.Runtime.FileFormats.Exceptions;

public sealed class FileFormatNotReadableException(string formatId)
    : InvalidOperationException($"Format '{formatId}' is not readable.");