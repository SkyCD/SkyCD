using Microsoft.Extensions.Logging;
using Xunit;

namespace SkyCD.App.Tests;

public sealed class LaunchLogLevelTests
{
    [Fact]
    public void DesktopOptionLeavesNoCommandArguments()
    {
        Assert.True(Program.TryParseLogLevel(["--log-level", "debug"], out var args, out var level));
        Assert.Empty(args);
        Assert.Equal(LogLevel.Debug, level);
    }

    [Fact]
    public void GlobalOptionPreservesCommandAndLiteralArguments()
    {
        Assert.True(Program.TryParseLogLevel(
            ["plugins", "list", "--log-level=Warning", "--", "--log-level"], out var args, out var level));
        Assert.Equal(new[] { "plugins", "list", "--", "--log-level" }, args);
        Assert.Equal(LogLevel.Warning, level);
    }

    [Fact]
    public void DefaultIsInformation()
    {
        Assert.True(Program.TryParseLogLevel(["--version"], out var args, out var level));
        Assert.Equal(new[] { "--version" }, args);
        Assert.Equal(LogLevel.Information, level);
    }

    [Theory]
    [InlineData("--log-level")]
    [InlineData("--log-level=banana")]
    [InlineData("--log-level=-1")]
    [InlineData("--log-level=7")]
    [InlineData("--log-level=99")]
    [InlineData("--log-level=Debug,Critical")]
    public void InvalidLevelIsRejected(string argument)
    {
        Assert.False(Program.TryParseLogLevel([argument], out _, out _));
    }

    [Theory]
    [InlineData("0", LogLevel.Trace)]
    [InlineData("1", LogLevel.Debug)]
    [InlineData("2", LogLevel.Information)]
    [InlineData("3", LogLevel.Warning)]
    [InlineData("4", LogLevel.Error)]
    [InlineData("5", LogLevel.Critical)]
    [InlineData("6", LogLevel.None)]
    public void NumericAliasesMapToNamedLevels(string value, LogLevel expected)
    {
        Assert.True(Program.TryParseLogLevel(["--log-level", value], out var args, out var level));
        Assert.Empty(args);
        Assert.Equal(expected, level);
    }

    [Fact]
    public void DuplicateOptionIsRejected()
    {
        Assert.False(Program.TryParseLogLevel(["--log-level=Debug", "--log-level=None"], out _, out _));
    }
}
