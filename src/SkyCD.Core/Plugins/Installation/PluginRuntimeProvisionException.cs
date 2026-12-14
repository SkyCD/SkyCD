using System;
using SkyCD.Plugin.Runtime.Installation;
using SkyCD.Plugin.Runtime.Installation.Exceptions;

namespace SkyCD.Core.Plugins.Installation;

internal sealed class PluginRuntimeProvisionException(string pluginId, Exception cause)
    : PluginInstallException($"Could not prepare required runtimes for '{pluginId}': {cause.Message}",
        PluginInstallFailureReason.RuntimeUnavailable)
{
    public Exception Cause { get; } = cause;
}
