namespace SkyCD.Plugin.Metadata.ConfigFiles.Parsing;

internal sealed class SystemdFormatReader : LineFormatReader
{
    public override string Format => "systemd";

    protected override bool RecognizeContinuation => true;

    protected override ConfigLineKind Classify(string line) =>
        line[0] is '#' or ';' ? ConfigLineKind.Comment
            : line[0] == '[' && line[^1] == ']' ? ConfigLineKind.Section
            : line.Contains('=') ? ConfigLineKind.Key : ConfigLineKind.Invalid;
}
