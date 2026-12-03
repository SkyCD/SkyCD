using System;
using System.Collections.Generic;
using Microsoft.Extensions.Logging;
using SkyCD.Plugin.Runtime.Logging;
using SkyCD.SDK.Capabilities.Logging;
using Xunit;

namespace SkyCD.Plugin.Runtime.Tests;

public sealed class HostPluginLoggerTests
{
    [Theory]
    [InlineData(LogLevel.Information, PluginLogLevel.Information)]
    [InlineData(LogLevel.Debug, PluginLogLevel.Debug)]
    [InlineData(LogLevel.None, PluginLogLevel.None)]
    public void ReportsThresholdAndForwardsOnlyEnabledMessages(LogLevel threshold, PluginLogLevel expected)
    {
        var sink = new RecordingLogger(threshold);
        var logger = new HostPluginLogger(sink);

        Assert.Equal(expected, logger.MinimumLevel);
        logger.Log(PluginLogLevel.Trace, "Trace");
        logger.Log(PluginLogLevel.Information, "Information");
        logger.Log(PluginLogLevel.None, "None");

        if (threshold == LogLevel.None)
        {
            Assert.Empty(sink.Messages);
        }
        else
        {
            Assert.Equal("Information", Assert.Single(sink.Messages));
        }
    }

    private sealed class RecordingLogger(LogLevel threshold) : ILogger
    {
        public List<string> Messages { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel >= threshold && logLevel < LogLevel.None;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter) => Messages.Add(formatter(state, exception));
    }
}
