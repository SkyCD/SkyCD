using System;
using SkyCD.SDK.Services;

namespace SkyCD.Plugin.Runtime.ExternalRuntimes.Exceptions;

public sealed class RuntimeUnavailableException(RuntimeKind kind)
    : InvalidOperationException($"A compatible {kind} installation could not be provisioned.");
