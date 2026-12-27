using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Plugin.Host.Exceptions;

namespace SkyCD.Plugin.Host.Media;

/// <summary>Applies one cumulative byte budget to every read during a gathering invocation.</summary>
internal sealed class MetadataReadStream(Stream source, long budget, CancellationToken operationToken) : Stream
{
    private long remaining = budget;
    private bool disposed;

    public override bool CanRead => !disposed && source.CanRead;
    public override bool CanSeek => !disposed && source.CanSeek;
    public override bool CanWrite => false;

    public override long Length
    {
        get
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            return source.Length;
        }
    }

    public override long Position
    {
        get
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            return source.Position;
        }
        set
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            source.Position = value;
        }
    }

    public override long Seek(long offset, SeekOrigin origin)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        operationToken.ThrowIfCancellationRequested();
        return source.Seek(offset, origin);
    }

    public override int Read(byte[] buffer, int offset, int count) =>
        Read(buffer.AsSpan(offset, count));

    public override int Read(Span<byte> buffer)
    {
        operationToken.ThrowIfCancellationRequested();
        var count = Reserve(buffer.Length);
        return count == 0 ? 0 : source.Read(buffer[..count]);
    }

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(operationToken, cancellationToken);
        linked.Token.ThrowIfCancellationRequested();
        var count = Reserve(buffer.Length);
        return count == 0 ? 0 : await source.ReadAsync(buffer[..count], linked.Token).ConfigureAwait(false);
    }

    private int Reserve(int requested)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (source.CanSeek)
            requested = (int)Math.Min(requested, Math.Max(0, source.Length - source.Position));

        if (requested > remaining)
            throw new MediaLimitExceededException("source bytes");

        remaining -= requested;
        return requested;
    }

    public override void Flush() => ObjectDisposedException.ThrowIf(disposed, this);
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (disposing && !disposed)
        {
            disposed = true;
            source.Dispose();
        }

        base.Dispose(disposing);
    }

    public override async ValueTask DisposeAsync()
    {
        if (disposed)
            return;

        disposed = true;
        await source.DisposeAsync().ConfigureAwait(false);
        GC.SuppressFinalize(this);
    }
}
