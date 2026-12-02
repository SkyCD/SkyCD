using System;

namespace SkyCD.Plugin.Runtime.Configuration;

internal sealed class PluginSettingsCommitRejectedException : Exception
{
    public PluginSettingsCommitRejectedException()
        : base("A plugin settings commit was rejected.")
    {
    }
}
