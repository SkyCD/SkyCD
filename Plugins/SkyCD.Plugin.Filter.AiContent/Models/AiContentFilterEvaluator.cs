using System;
using System.IO;
using System.Linq;
using System.Text;

namespace SkyCD.Plugin.Filter.AiContent.Models;

/// <summary>
/// Pure prompt and verdict handling for the AI content filter. An empty prompt disables the
/// filter; an unrecognized verdict fails open so files are never lost to a filter error.
/// </summary>
public static class AiContentFilterEvaluator
{
    /// <summary>Maximum text bytes read from a local file for the filter input.</summary>
    public const int MaxTextHeadBytes = 32 * 1024;

    private const string VerdictContract =
        "Reply with exactly one word: EXCLUDE when the file matches the rule above, otherwise INCLUDE.";

    private static readonly string[] ExcludeTokens =
        ["EXCLUDE", "EXCLUDED", "YES", "TRUE", "DROP", "SKIP", "REMOVE"];

    private static readonly string[] IncludeTokens =
        ["INCLUDE", "INCLUDED", "NO", "FALSE", "KEEP"];

    public static bool IsPromptActive(string? prompt) => !string.IsNullOrWhiteSpace(prompt);

    public static string BuildInstructions(string prompt) =>
        prompt.Trim() + Environment.NewLine + Environment.NewLine + VerdictContract;

    public static string BuildInput(string fileName, long size, string? mimeType, string? textHead)
    {
        var builder = new StringBuilder();
        builder.Append("File name: ").AppendLine(fileName);
        builder.Append("Size in bytes: ").AppendLine(size.ToString(System.Globalization.CultureInfo.InvariantCulture));
        if (!string.IsNullOrWhiteSpace(mimeType))
        {
            builder.Append("MIME type: ").AppendLine(mimeType);
        }

        if (!string.IsNullOrWhiteSpace(textHead))
        {
            builder.AppendLine("File content excerpt:");
            builder.AppendLine(textHead);
        }

        return builder.ToString();
    }

    /// <summary>
    /// Reads a bounded text head from a local file. Returns null when the file is missing,
    /// unreadable or binary, so the caller falls back to metadata-only input.
    /// </summary>
    public static string? ReadTextHead(string? fullPath, int maxBytes = MaxTextHeadBytes)
    {
        if (string.IsNullOrWhiteSpace(fullPath) || maxBytes <= 0)
        {
            return null;
        }

        try
        {
            using var stream = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            var length = (int)Math.Min(stream.Length, maxBytes);
            if (length == 0)
            {
                return null;
            }

            var buffer = new byte[length];
            var read = 0;
            while (read < length)
            {
                var chunk = stream.Read(buffer, read, length - read);
                if (chunk == 0)
                {
                    break;
                }

                read += chunk;
            }

            if (ContainsBinary(buffer, read))
            {
                return null;
            }

            return Encoding.UTF8.GetString(buffer, 0, read);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
            or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>
    /// Parses the AI verdict. Returns false for unrecognized output so the caller fails open.
    /// </summary>
    public static bool TryParseVerdict(string? response, out bool exclude)
    {
        exclude = false;
        if (string.IsNullOrWhiteSpace(response))
        {
            return false;
        }

        var token = response.Trim().Trim('"', '\'', '`', '*', '#').Trim();
        var word = token.Split(
            [' ', '\t', '\r', '\n', '.', ',', '!', '?', ':', ';', '(', ')'],
            StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
        if (string.IsNullOrEmpty(word))
        {
            return false;
        }

        foreach (var excludeToken in ExcludeTokens)
        {
            if (word.Equals(excludeToken, StringComparison.OrdinalIgnoreCase))
            {
                exclude = true;
                return true;
            }
        }

        foreach (var includeToken in IncludeTokens)
        {
            if (word.Equals(includeToken, StringComparison.OrdinalIgnoreCase))
            {
                exclude = false;
                return true;
            }
        }

        return false;
    }

    private static bool ContainsBinary(byte[] buffer, int length)
    {
        for (var index = 0; index < length; index++)
        {
            if (buffer[index] == 0)
            {
                return true;
            }
        }

        return false;
    }
}
