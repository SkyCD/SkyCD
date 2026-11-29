namespace SkyCD.Plugin.Metadata.ConfigFiles.Parsing;

internal sealed class GitConfigFormatReader : LineFormatReader
{
    public override string Format => "git-config";

    protected override bool RecognizeContinuation => true;

    protected override ConfigLineKind Classify(string line) =>
        line[0] is '#' or ';' ? ConfigLineKind.Comment
            : line[0] == '[' ? (line.Contains(']') ? ConfigLineKind.Section : ConfigLineKind.Invalid)
            : char.IsAsciiLetter(line[0]) ? ConfigLineKind.Key : ConfigLineKind.Invalid;
}
