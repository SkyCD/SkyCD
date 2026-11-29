using System;

namespace SkyCD.Plugin.Metadata.ConfigFiles.Parsing;

internal sealed class SshConfigFormatReader : LineFormatReader
{
    public override string Format => "ssh-config";

    protected override ConfigLineKind Classify(string line) =>
        line[0] == '#' ? ConfigLineKind.Comment : ClassifyDirective(line);

    private static ConfigLineKind ClassifyDirective(string line)
    {
        var separator = line.AsSpan().IndexOfAny(' ', '\t', '=');
        if (separator <= 0)
        {
            return ConfigLineKind.Invalid;
        }

        var keyword = line.AsSpan(0, separator);
        return keyword.Equals("Host", StringComparison.OrdinalIgnoreCase)
            || keyword.Equals("Match", StringComparison.OrdinalIgnoreCase)
            ? ConfigLineKind.Section : ConfigLineKind.Key;
    }
}
