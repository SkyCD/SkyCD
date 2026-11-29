namespace SkyCD.Plugin.Metadata.ConfigFiles.Parsing;

internal sealed class IgnoreFormatReader : LineFormatReader
{
    public override string Format => "ignore";

    protected override ConfigLineKind Classify(string line) =>
        line[0] == '#' ? ConfigLineKind.Comment : ConfigLineKind.Rule;
}
