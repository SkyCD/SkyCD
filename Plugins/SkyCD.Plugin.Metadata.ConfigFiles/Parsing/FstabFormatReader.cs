namespace SkyCD.Plugin.Metadata.ConfigFiles.Parsing;

internal sealed class FstabFormatReader : LineFormatReader
{
    public override string Format => "fstab";

    protected override ConfigLineKind Classify(string line) =>
        line[0] == '#' ? ConfigLineKind.Comment
            : line.Split((char[]?)null, System.StringSplitOptions.RemoveEmptyEntries).Length >= 4
                ? ConfigLineKind.Rule : ConfigLineKind.Invalid;
}
