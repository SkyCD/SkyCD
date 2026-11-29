namespace SkyCD.Plugin.Metadata.ConfigFiles.Parsing;

internal sealed class DesktopEntryFormatReader : LineFormatReader
{
    public override string Format => "desktop-entry";

    protected override ConfigLineKind Classify(string line) =>
        line[0] == '#' ? ConfigLineKind.Comment
            : line[0] == '[' && line[^1] == ']' ? ConfigLineKind.Section
            : line.Contains('=') ? ConfigLineKind.Key : ConfigLineKind.Invalid;
}
