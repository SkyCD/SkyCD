namespace SkyCD.Plugin.Metadata.ConfigFiles.Parsing;

internal sealed class NpmRcFormatReader : LineFormatReader
{
    public override string Format => "npmrc";

    protected override ConfigLineKind Classify(string line) =>
        line[0] is '#' or ';' ? ConfigLineKind.Comment
            : line.Contains('=') ? ConfigLineKind.Key : ConfigLineKind.Invalid;
}
