using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using Kajabity.Tools.Java;
using SkyCD.Plugin.Metadata.ConfigFiles.Models;

namespace SkyCD.Plugin.Metadata.ConfigFiles.Parsing;

internal sealed class JavaPropertiesFormatReader : IConfigFormatReader
{
    public string Format => "java-properties";

    public ConfigFilesFacts Read(byte[] bytes, ConfigFilesPluginOptions options, CancellationToken cancellationToken)
    {
        using var stream = new MemoryStream(bytes, writable: false);
        try
        {
            var properties = new JavaProperties();
            properties.Load(stream, Encoding.Latin1);
            cancellationToken.ThrowIfCancellationRequested();
            return new ConfigFilesFacts
            {
                Format = Format,
                Valid = true,
                ByteLength = bytes.LongLength,
                KeyCount = properties.Count,
                TopLevelKeys = properties.Keys.Take(options.MaxTopLevelNames).ToArray()
            };
        }
        catch (ParseException)
        {
            return ConfigFilesDocumentReader.Invalid(Format, bytes.LongLength);
        }
    }
}
