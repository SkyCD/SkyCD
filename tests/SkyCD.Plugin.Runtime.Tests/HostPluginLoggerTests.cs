using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Extensions.Logging;
using SkyCD.Plugin.Runtime.Logging;
using SkyCD.SDK.Capabilities.Logging;
using Xunit;
using ILogger = Microsoft.Extensions.Logging.ILogger;

namespace SkyCD.Plugin.Runtime.Tests;

public sealed class HostPluginLoggerTests
{
    [Theory]
    [InlineData(LogLevel.None, PluginLogLevel.None)]
    [InlineData(LogLevel.Critical, PluginLogLevel.Critical)]
    [InlineData(LogLevel.Error, PluginLogLevel.Error)]
    [InlineData(LogLevel.Warning, PluginLogLevel.Warning)]
    [InlineData(LogLevel.Information, PluginLogLevel.Information)]
    [InlineData(LogLevel.Debug, PluginLogLevel.Debug)]
    [InlineData(LogLevel.Trace, PluginLogLevel.Trace)]
    public void ReportsThresholdAndForwardsOnlyEnabledMessages(LogLevel threshold, PluginLogLevel expected)
    {
        var sink = new RecordingLogger(threshold);
        var logger = new HostPluginLogger(sink);

        Assert.Equal(expected, logger.MinimumLevel);
        foreach (var level in Enum.GetValues<PluginLogLevel>())
        {
            logger.Log(level, level.ToString());
        }

        Assert.Equal(Enum.GetValues<LogLevel>().Where(level => level >= threshold && level < LogLevel.None)
            .Reverse().Select(level => (level, level.ToString())), sink.Messages);
    }

    private sealed class RecordingLogger(LogLevel threshold) : Microsoft.Extensions.Logging.ILogger
    {
        public List<(LogLevel Level, string Message)> Messages { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel >= threshold && logLevel < LogLevel.None;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter) => Messages.Add((logLevel, formatter(state, exception)));
    }
}
