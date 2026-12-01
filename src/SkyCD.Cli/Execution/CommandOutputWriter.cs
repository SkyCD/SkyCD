using System;
using System.IO;
using System.Text;
using System.Threading.Tasks;

namespace SkyCD.Cli.Execution;

/// <summary>Tracks stdout written by one command without buffering or owning the destination.</summary>
internal sealed class CommandOutputWriter : TextWriter
{
    private readonly TextWriter destination;

    public CommandOutputWriter(TextWriter destination) : base(destination.FormatProvider)
    {
        this.destination = destination;
        NewLine = destination.NewLine;
    }

    public override Encoding Encoding => destination.Encoding;

    public bool HasWritten { get; private set; }

    public override void Write(char value)
    {
        destination.Write(value);
        HasWritten = true;
    }

    public override void Write(string? value)
    {
        destination.Write(value);
        HasWritten |= !string.IsNullOrEmpty(value);
    }

    public override void Write(char[] buffer, int index, int count)
    {
        destination.Write(buffer, index, count);
        HasWritten |= count > 0;
    }

    public override void Write(ReadOnlySpan<char> buffer)
    {
        destination.Write(buffer);
        HasWritten |= !buffer.IsEmpty;
    }

    public override void Flush() => destination.Flush();

    public override Task FlushAsync() => destination.FlushAsync();
}
