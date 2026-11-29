using System.Threading;
using SkyCD.Plugin.Metadata.ConfigFiles.Models;

namespace SkyCD.Plugin.Metadata.ConfigFiles.Parsing;

internal interface IConfigFormatReader
{
    string Format { get; }

    ConfigFilesFacts Read(byte[] bytes, ConfigFilesPluginOptions options, CancellationToken cancellationToken);
}
