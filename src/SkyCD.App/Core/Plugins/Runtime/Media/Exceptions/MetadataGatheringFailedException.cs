using System;

namespace SkyCD.Plugin.Host.Exceptions;

public sealed class MetadataGatheringFailedException(string pluginId, string sourceId, Exception cause)
    : Exception($"Metadata source '{sourceId}' failed.", cause)
{
    public string PluginId { get; } = pluginId;
}
