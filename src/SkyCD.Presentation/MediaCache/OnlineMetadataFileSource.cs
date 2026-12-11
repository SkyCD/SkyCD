using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;

namespace SkyCD.Presentation.MediaCache;

internal sealed class OnlineMetadataFileSource(string path, long length) : Stream
{
    private readonly object gate = new();
    private SafeFileHandle? handle;
    private bool disposed;
    private long remaining = 1024 * 1024;

    public override bool CanRead => !disposed;
    public override bool CanSeek => !disposed;
    public override bool CanWrite => false;
    public override long Length => length;
    public override long Position
    {
        get;
        set
        {
            ArgumentOutOfRangeException.ThrowIfNegative(value);
            field = value;
        }
    }

    public override long Seek(long offset, SeekOrigin origin)
    {
        Position = origin switch
        {
            SeekOrigin.Begin => offset,
            SeekOrigin.Current => checked(Position + offset),
            SeekOrigin.End => checked(Length + offset),
            _ => throw new ArgumentOutOfRangeException(nameof(origin))
        };
        return Position;
    }

    public override int Read(byte[] buffer, int offset, int count) =>
        ReadAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        var count = (int)Math.Min(buffer.Length, Math.Max(0, length - Position));
        if (count == 0) return 0;
        var bytes = await ReadRangeAsync(Position, count, cancellationToken).ConfigureAwait(false);
        bytes.CopyTo(buffer);
        Position += bytes.Length;
        return bytes.Length;
    }

    public override void Flush() => ObjectDisposedException.ThrowIf(disposed, this);
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    private async ValueTask<ReadOnlyMemory<byte>> ReadRangeAsync(long offset, int count,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        ArgumentOutOfRangeException.ThrowIfNegative(count);

        SafeFileHandle file;
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (offset > length || count > length - offset || count > remaining)
                return ReadOnlyMemory<byte>.Empty;

            Interlocked.Add(ref remaining, -count);
            file = handle ??= File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.Read,
                FileOptions.Asynchronous | FileOptions.RandomAccess);
        }

        if (RandomAccess.GetLength(file) != length) return ReadOnlyMemory<byte>.Empty;

        var bytes = new byte[count];
        var read = 0;
        while (read < count)
        {
            var received = await RandomAccess.ReadAsync(file, bytes.AsMemory(read), offset + read, cancellationToken)
                .ConfigureAwait(false);
            if (received == 0) return ReadOnlyMemory<byte>.Empty;
            read += received;
        }
        return RandomAccess.GetLength(file) == length ? bytes : ReadOnlyMemory<byte>.Empty;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            lock (gate)
            {
                disposed = true;
                handle?.Dispose();
            }
        }
        base.Dispose(disposing);
    }
}
