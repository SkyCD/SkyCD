namespace SkyCD.Plugin.Metadata.ConfigFiles.Parsing;

internal sealed class CapabilityFormatReader : LineFormatReader
{
    public override string Format => "bsd-capability";

    protected override bool RecognizeContinuation => true;

    protected override ConfigLineKind Classify(string line) =>
        line[0] == '#' ? ConfigLineKind.Comment
            : line.Contains(':') ? ConfigLineKind.Rule : ConfigLineKind.Invalid;
}
