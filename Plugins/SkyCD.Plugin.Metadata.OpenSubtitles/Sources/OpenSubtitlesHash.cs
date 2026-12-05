using System;
using System.Buffers.Binary;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Capabilities.Media;

namespace SkyCD.Plugin.Metadata.OpenSubtitles.Sources;

internal static class OpenSubtitlesHash
{
    private const int BlockSize = 64 * 1024;

    internal static async Task<string?> ComputeAsync(IMediaSource source, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var length = source.Length;
        if (length < 2 * BlockSize || source.RemainingReadBytes < 2 * BlockSize) return null;

        try
        {
            var first = await source.ReadAsync(0, BlockSize, cancellationToken).ConfigureAwait(false);
            if (first.Length != BlockSize) return null;
            var hash = AddBlock((ulong)length, first.Span);
            var last = await source.ReadAsync(length - BlockSize, BlockSize, cancellationToken).ConfigureAwait(false);
            if (last.Length != BlockSize) return null;

            return AddBlock(hash, last.Span).ToString("x16", CultureInfo.InvariantCulture);
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static ulong AddBlock(ulong sum, ReadOnlySpan<byte> block)
    {
        for (var offset = 0; offset < block.Length; offset += sizeof(ulong))
            sum = unchecked(sum + BinaryPrimitives.ReadUInt64LittleEndian(block[offset..]));

        return sum;
    }
}
