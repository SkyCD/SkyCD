namespace SkyCD.Plugin.Metadata.ConfigFiles.Parsing;

internal sealed class RcConfFormatReader : LineFormatReader
{
    public override string Format => "rc-conf";

    protected override ConfigLineKind Classify(string line) =>
        line[0] == '#' ? ConfigLineKind.Comment
            : Assignment.IsMatch(line) ? ConfigLineKind.Key : ConfigLineKind.Continuation;

    private static readonly System.Text.RegularExpressions.Regex Assignment =
        new("^[a-zA-Z_][a-zA-Z0-9_]*=", System.Text.RegularExpressions.RegexOptions.NonBacktracking);
}
