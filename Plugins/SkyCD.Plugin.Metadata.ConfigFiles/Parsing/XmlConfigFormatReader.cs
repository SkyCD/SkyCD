using System.IO;
using System.Linq;
using System.Threading;
using System.Xml;
using System.Xml.Linq;
using SkyCD.Plugin.Metadata.ConfigFiles.Models;

namespace SkyCD.Plugin.Metadata.ConfigFiles.Parsing;

internal class XmlConfigFormatReader : IConfigFormatReader
{
    public virtual string Format => "xml-config";

    protected virtual bool SupportsRoot(XElement root) => true;

    protected virtual System.Collections.Generic.IEnumerable<string> ReadKeys(XElement root) =>
        root.Elements().Select(element => element.Name.LocalName);

    public ConfigFilesFacts Read(byte[] bytes, ConfigFilesPluginOptions options, CancellationToken cancellationToken)
    {
        using var stream = new MemoryStream(bytes, writable: false);
        using var reader = XmlReader.Create(stream, new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Ignore,
            XmlResolver = null
        });
        try
        {
            reader.MoveToContent();
            if (reader.NodeType != XmlNodeType.Element)
            {
                return ConfigFilesDocumentReader.Invalid(Format, bytes.LongLength);
            }

            var root = (XElement)XNode.ReadFrom(reader);
            while (reader.Read())
            {
                cancellationToken.ThrowIfCancellationRequested();
            }

            if (!SupportsRoot(root))
            {
                return ConfigFilesDocumentReader.Invalid(Format, bytes.LongLength);
            }

            var keys = ReadKeys(root);
            return new ConfigFilesFacts
            {
                Format = Format,
                Valid = true,
                ByteLength = bytes.LongLength,
                KeyCount = keys.Count(),
                TopLevelKeys = keys.Take(options.MaxTopLevelNames).ToArray()
            };
        }
        catch (XmlException exception)
        {
            return ConfigFilesDocumentReader.Invalid(Format, bytes.LongLength, "invalid",
                exception.LineNumber, exception.LinePosition);
        }
    }
}
