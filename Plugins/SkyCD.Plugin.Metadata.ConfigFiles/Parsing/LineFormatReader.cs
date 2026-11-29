using System.IO;
using System.Threading;
using SkyCD.Plugin.Metadata.ConfigFiles.Models;

namespace SkyCD.Plugin.Metadata.ConfigFiles.Parsing;

internal abstract class LineFormatReader : IConfigFormatReader
{
    public abstract string Format { get; }

    protected abstract ConfigLineKind Classify(string line);

    protected virtual bool RecognizeContinuation => false;

    public ConfigFilesFacts Read(byte[] bytes, ConfigFilesPluginOptions options, CancellationToken cancellationToken)
    {
        using var stream = new MemoryStream(bytes, writable: false);
        using var reader = new StreamReader(stream);
        var lineNumber = 0;
        var keys = 0;
        var comments = 0;
        var sections = 0;
        var rules = 0;
        var continuation = false;
        while (reader.ReadLine() is { } raw)
        {
            cancellationToken.ThrowIfCancellationRequested();
            lineNumber++;
            var line = raw.Trim();
            if (line.Length == 0)
            {
                continue;
            }

            var kind = continuation ? ConfigLineKind.Continuation : Classify(line);
            continuation = RecognizeContinuation
                && kind is not (ConfigLineKind.Invalid or ConfigLineKind.Comment)
                && EndsWithUnescapedBackslash(line);
            switch (kind)
            {
                case ConfigLineKind.Section: sections++; break;
                case ConfigLineKind.Key: keys++; break;
                case ConfigLineKind.Comment: comments++; break;
                case ConfigLineKind.Rule: rules++; break;
                case ConfigLineKind.Invalid:
                    return ConfigFilesDocumentReader.Invalid(Format, bytes.LongLength, line: lineNumber);
            }
        }

        return new ConfigFilesFacts
        {
            Format = Format,
            Valid = true,
            ByteLength = bytes.LongLength,
            KeyCount = keys,
            CommentCount = comments,
            SectionCount = sections,
            RuleCount = rules
        };
    }

    private static bool EndsWithUnescapedBackslash(string line)
    {
        var index = line.Length;
        while (index > 0 && line[index - 1] == '\\')
        {
            index--;
        }

        return (line.Length - index) % 2 != 0;
    }
}
