namespace SkyCD.Plugin.Metadata.ConfigFiles.Parsing;

internal enum ConfigLineKind
{
    Invalid,
    Section,
    Key,
    Comment,
    Rule,
    Continuation
}
