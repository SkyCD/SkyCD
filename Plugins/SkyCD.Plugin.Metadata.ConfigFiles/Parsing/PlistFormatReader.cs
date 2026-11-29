using System.Collections.Generic;
using System.Linq;
using System.Xml.Linq;

namespace SkyCD.Plugin.Metadata.ConfigFiles.Parsing;

internal sealed class PlistFormatReader : XmlConfigFormatReader
{
    public override string Format => "plist";

    protected override bool SupportsRoot(XElement root) => root.Name == "plist";

    protected override IEnumerable<string> ReadKeys(XElement root) =>
        root.Element("dict")?.Elements("key").Select(element => element.Value) ?? [];
}
