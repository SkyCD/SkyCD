using System;
using SkyCD.SDK.Services;

namespace SkyCD.Plugin.Runtime.ExternalRuntimes;

public sealed class RuntimeInUseException(RuntimeKind kind)
    : InvalidOperationException($"Installed plugins still require {kind}.");
