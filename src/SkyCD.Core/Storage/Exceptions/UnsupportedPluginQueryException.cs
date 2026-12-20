using System;

namespace SkyCD.Core.Storage.Exceptions;

internal sealed class UnsupportedPluginQueryException(string operation)
    : NotSupportedException($"The plugin query does not support {operation}.");
