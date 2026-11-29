namespace SkyCD.Plugin.Metadata.ConfigFiles.Parsing;

internal sealed class InfFormatReader : LineFormatReader
{
    public override string Format => "inf";

    protected override bool RecognizeContinuation => true;

    protected override ConfigLineKind Classify(string line) =>
        line[0] == ';' ? ConfigLineKind.Comment
            : line[0] == '[' && line.Contains(']') ? ConfigLineKind.Section
            : line.Contains('=') ? ConfigLineKind.Key : ConfigLineKind.Rule;
}
