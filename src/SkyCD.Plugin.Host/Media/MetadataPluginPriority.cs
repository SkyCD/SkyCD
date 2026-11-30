using System.Globalization;
using System.Linq;
using System.Reflection;
using SkyCD.SDK.Capabilities;

namespace SkyCD.Plugin.Host.Media;

internal static class MetadataPluginPriority
{
    internal static int? Read(IPluginCapability capability) =>
        int.TryParse(ReadAssemblyMetadata(capability, "SkyCD.Metadata.Priority"),
            NumberStyles.Integer, CultureInfo.InvariantCulture, out var priority)
            ? priority
            : null;

    internal static string? ReadAssemblyMetadata(IPluginCapability capability, string key) =>
        capability?.GetType().Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(attribute => attribute.Key == key)?.Value;
}
