using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;
using SkyCD.SDK.Capabilities.Media;

namespace SkyCD.Presentation.MediaCache;

internal sealed class OnlineMetadataFileSource(string path, long length) : IMediaSource, IDisposable
{
    private readonly object gate = new();
    private SafeFileHandle? handle;
    private bool disposed;
    private long remaining = 1024 * 1024;

    public long Length => length;
    public long RemainingReadBytes => Interlocked.Read(ref remaining);

    public async ValueTask<ReadOnlyMemory<byte>> ReadAsync(long offset, int count,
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

    public void Dispose()
    {
        lock (gate)
        {
            disposed = true;
            handle?.Dispose();
        }
    }
}
