using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Plugin.Metadata.Ai.Exceptions;
using SkyCD.SDK.Capabilities.ArtificialIntelligence;
using SkyCD.SDK.Capabilities.Media;

namespace SkyCD.Plugin.Metadata.Ai.Sources;

internal static class OriginalDescriptionInput
{
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    internal static async Task<(string? Text, AttachedFile? Attachment)> ReadAsync(DescriptionOriginalFile original,
        int maximumBytes, CancellationToken cancellationToken)
    {
        if (original.Length <= 0 || original.Length > maximumBytes)
            throw new OriginalDescriptionInputException(original.Name);

        var file = new FileInfo(original.FullPath);
        if (!Matches(file, original))
            throw new OriginalDescriptionInputException(original.Name);

        var bytes = new byte[(int)original.Length];
        await using (var stream = file.Open(FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            await stream.ReadExactlyAsync(bytes, cancellationToken).ConfigureAwait(false);
            file.Refresh();
            if (stream.Length != original.Length || !Matches(file, original))
                throw new OriginalDescriptionInputException(original.Name);
        }

        var mediaType = Path.GetExtension(original.Name).ToLowerInvariant() switch
        {
            ".jpg" or ".jpeg" => "image/jpeg",
            ".png" => "image/png",
            ".gif" => "image/gif",
            ".webp" => "image/webp",
            ".wav" => "audio/wav",
            ".mp3" => "audio/mpeg",
            ".flac" => "audio/flac",
            ".ogg" => "audio/ogg",
            _ => null
        };
        if (mediaType is not null)
            return (null, new AttachedFile(mediaType, bytes, original.Name));

        try
        {
            return (DecodeText(bytes), null);
        }
        catch (DecoderFallbackException)
        {
            throw new OriginalDescriptionInputException(original.Name);
        }
    }

    private static bool Matches(FileInfo file, DescriptionOriginalFile original) =>
        file.Exists && file.Length == original.Length && file.LastWriteTimeUtc == original.LastWriteTimeUtc;

    private static string? DecodeText(ReadOnlySpan<byte> bytes)
    {
        var text = StrictUtf8.GetString(bytes.StartsWith(Encoding.UTF8.Preamble) ? bytes[Encoding.UTF8.Preamble.Length..] : bytes);
        foreach (var character in text)
        {
            if (char.IsControl(character) && character is not ('\t' or '\r' or '\n'))
                return null;
        }
        return text;
    }
}
