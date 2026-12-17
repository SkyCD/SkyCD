using System;
using SkyCD.SDK.Services;

namespace SkyCD.Plugin.Runtime.ExternalRuntimes.Exceptions;

public sealed class RuntimeVersionTooOldException(RuntimeKind kind, Version found, Version minimum)
    : InvalidOperationException($"The selected {kind} installation is version {found}. Version {minimum} or newer is required.");
