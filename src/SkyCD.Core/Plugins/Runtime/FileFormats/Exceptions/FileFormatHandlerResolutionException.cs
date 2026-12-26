using System;

namespace SkyCD.Core.Plugins.Runtime.FileFormats.Exceptions;

public sealed class FileFormatHandlerResolutionException()
    : InvalidOperationException("Unable to resolve file format handler.");