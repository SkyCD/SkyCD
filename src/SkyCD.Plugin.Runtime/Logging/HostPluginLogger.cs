using Microsoft.Extensions.Logging;
using SkyCD.SDK.Capabilities.Logging;

namespace SkyCD.Plugin.Runtime.Logging;

internal sealed class HostPluginLogger(ILogger logger) : IPluginLogger
{
    public PluginLogLevel MinimumLevel
    {
        get
        {
            for (var level = PluginLogLevel.Trace; level < PluginLogLevel.None; level++)
            {
                if (IsEnabled(level))
                {
                    return level;
                }
            }

            return PluginLogLevel.None;
        }
    }

    public bool IsEnabled(PluginLogLevel level) => level is >= PluginLogLevel.Trace and < PluginLogLevel.None
        && logger.IsEnabled((LogLevel)level);

    public void Log(PluginLogLevel level, string message)
    {
        if (IsEnabled(level))
        {
            logger.Log((LogLevel)level, "{PluginMessage}", message);
        }
    }
}
