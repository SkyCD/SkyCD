using System;

namespace SkyCD.Core.Plugins.Runtime.FileFormats.Exceptions;

public sealed class FileFormatReadOnlyException(string formatId)
    : InvalidOperationException($"Format '{formatId}' is read-only.");