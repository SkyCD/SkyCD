using System;

namespace SkyCD.Core.Plugins.Runtime.FileFormats.Exceptions;

public sealed class AmbiguousCatalogSaveFormatException(string fileName)
    : InvalidOperationException($"Multiple catalog formats match '{fileName}'. Use Save As and select a specific catalog format.");
