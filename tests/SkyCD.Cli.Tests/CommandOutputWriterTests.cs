using System;
using System.IO;
using SkyCD.Cli.Execution;
using Xunit;

namespace SkyCD.Cli.Tests;

public sealed class CommandOutputWriterTests
{
    [Fact]
    public void HasWritten_StaysFalseForEmptyWrites()
    {
        using var destination = new StringWriter();
        using var writer = new CommandOutputWriter(destination);

        writer.Write((string?)null);
        writer.Write(string.Empty);
        writer.Write(Array.Empty<char>(), 0, 0);
        writer.Write(ReadOnlySpan<char>.Empty);

        Assert.False(writer.HasWritten);
        Assert.Equal(string.Empty, destination.ToString());
    }

    [Fact]
    public void HasWritten_TurnsTrueOnContentAndForwardsIt()
    {
        using var destination = new StringWriter();
        using var writer = new CommandOutputWriter(destination);

        writer.Write("output");

        Assert.True(writer.HasWritten);
        Assert.Equal("output", destination.ToString());
    }

    [Fact]
    public void WriteChar_MarksWrittenAndForwards()
    {
        using var destination = new StringWriter();
        using var writer = new CommandOutputWriter(destination);

        writer.Write('x');

        Assert.True(writer.HasWritten);
        Assert.Equal("x", destination.ToString());
    }

    [Fact]
    public void WriteCharArray_RespectsIndexAndCount()
    {
        using var destination = new StringWriter();
        using var writer = new CommandOutputWriter(destination);

        writer.Write(['a', 'b', 'c'], 1, 1);

        Assert.True(writer.HasWritten);
        Assert.Equal("b", destination.ToString());
    }

    [Fact]
    public void Flush_ForwardsToDestination()
    {
        var destination = new FlushTrackingWriter();
        using var writer = new CommandOutputWriter(destination);

        writer.Flush();

        Assert.True(destination.Flushed);
    }

    private sealed class FlushTrackingWriter : StringWriter
    {
        public bool Flushed { get; private set; }

        public override void Flush() => Flushed = true;
    }
}
