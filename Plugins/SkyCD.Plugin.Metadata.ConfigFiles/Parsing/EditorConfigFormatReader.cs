namespace SkyCD.Plugin.Metadata.ConfigFiles.Parsing;

internal sealed class EditorConfigFormatReader : LineFormatReader
{
    public override string Format => "editorconfig";

    protected override ConfigLineKind Classify(string line) =>
        line[0] is '#' or ';' ? ConfigLineKind.Comment
            : line[0] == '[' && line[^1] == ']' ? ConfigLineKind.Section
            : line.Contains('=') ? ConfigLineKind.Key : ConfigLineKind.Invalid;
}
