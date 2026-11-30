using System;
using System.Text;

namespace SkyCD.Plugin.Feature.GenDesc.Rendering;

internal static class NfoPreview
{
    public const int Columns = 80;
    private const int TabWidth = 8;
    private static readonly Encoding DosEncoding = CodePagesEncodingProvider.Instance.GetEncoding(
        437, EncoderFallback.ReplacementFallback, DecoderFallback.ReplacementFallback)!;

    public static (string Text, bool WasLimited) Format(string text)
    {
        var lines = text.ReplaceLineEndings("\n").Split('\n');
        var result = new StringBuilder();
        var limited = false;
        for (var index = 0; index < lines.Length; index++)
        {
            if (index > 0)
            {
                result.Append('\n');
            }

            var line = lines[index];
            var representable = DosEncoding.GetString(DosEncoding.GetBytes(line));
            limited |= !string.Equals(line, representable, StringComparison.Ordinal);
            var column = 0;
            foreach (var character in representable)
            {
                if (character == '\t')
                {
                    var spaces = Math.Min(Columns - column, TabWidth - column % TabWidth);
                    result.Append(' ', spaces);
                    column += spaces;
                }
                else if (!char.IsControl(character) && column < Columns)
                {
                    result.Append(character);
                    column++;
                }
                else
                {
                    limited = true;
                }
            }
        }

        return (result.ToString(), limited);
    }
}
