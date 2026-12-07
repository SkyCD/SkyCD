using Microsoft.Extensions.Logging;
using SkyCD.SDK.Capabilities.Logging;

namespace SkyCD.Plugin.Runtime.Logging;

internal sealed class HostPluginLogger(Microsoft.Extensions.Logging.ILogger logger) : SDK.Capabilities.Logging.ILogger, IPluginLogger
{
    public PluginLogLevel MinimumLevel
    {
        get
        {
            for (var level = PluginLogLevel.Trace; level > PluginLogLevel.None; level--)
            {
                if (IsEnabled(level))
                {
                    return level;
                }
            }

            return PluginLogLevel.None;
        }
    }

    public bool IsEnabled(PluginLogLevel level)
    {
        var hostLevel = ToHostLevel(level);
        return hostLevel != LogLevel.None && logger.IsEnabled(hostLevel);
    }

    public void Log(PluginLogLevel level, string message)
    {
        if (IsEnabled(level))
        {
            logger.Log(ToHostLevel(level), "{PluginMessage}", message);
        }
    }

    private static LogLevel ToHostLevel(PluginLogLevel level) => level switch
    {
        PluginLogLevel.Critical => LogLevel.Critical,
        PluginLogLevel.Error => LogLevel.Error,
        PluginLogLevel.Warning => LogLevel.Warning,
        PluginLogLevel.Information => LogLevel.Information,
        PluginLogLevel.Debug => LogLevel.Debug,
        PluginLogLevel.Trace => LogLevel.Trace,
        _ => LogLevel.None
    };
}
