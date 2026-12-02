using System;

namespace SkyCD.Plugin.Runtime.Exceptions;

public sealed class AmbiguousCatalogSaveFormatException(string fileName)
    : InvalidOperationException($"Multiple catalog formats match '{fileName}'. Use Save As and select a specific catalog format.");
