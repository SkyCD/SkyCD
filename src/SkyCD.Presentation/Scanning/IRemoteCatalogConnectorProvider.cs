using System.Collections.Generic;
using SkyCD.SDK.Capabilities;

namespace SkyCD.Presentation.Scanning;

public interface IRemoteCatalogConnectorProvider : IPluginCapability
{
    IReadOnlyList<IRemoteCatalogConnector> Connectors { get; }
}
