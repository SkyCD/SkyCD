using System;

namespace SkyCD.Core.Plugins.Runtime.FileFormats.Exceptions;

public sealed class UnsupportedFileFormatException(string fileName)
    : InvalidOperationException($"Unsupported file format for '{fileName}'.");