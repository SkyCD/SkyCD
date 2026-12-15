using System;

namespace SkyCD.Presentation.Exceptions;

internal sealed class UnsupportedCatalogQueryException(string operation)
    : NotSupportedException($"The catalog query does not support {operation}.");
