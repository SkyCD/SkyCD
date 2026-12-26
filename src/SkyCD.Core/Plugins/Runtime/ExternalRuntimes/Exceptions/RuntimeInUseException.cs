using System;

namespace SkyCD.Plugin.Runtime.ExternalRuntimes.Exceptions;

public sealed class RuntimeInUseException(string providerId)
    : InvalidOperationException($"Installed plugins still require {providerId}.");
