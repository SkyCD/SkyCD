namespace SkyCD.Plugin.Metadata.ConfigFiles.Parsing;

internal sealed class GitAttributesFormatReader : LineFormatReader
{
    public override string Format => "gitattributes";

    protected override ConfigLineKind Classify(string line) =>
        line[0] == '#' ? ConfigLineKind.Comment : ConfigLineKind.Rule;
}
