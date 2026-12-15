using System.IO;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.SDK.Capabilities.Sources;

namespace Tests.PluginProvisioningProvider;

public sealed class ProvisioningProviderCapability : ICatalogFileSource
{
    public Task<Stream> OpenCatalogItemAsStreamAsync(CatalogRecord file, CancellationToken cancellationToken = default) =>
        Task.FromResult<Stream>(new MemoryStream());

    public override string ToString() => GetType().Assembly.GetName().Version?.ToString() ?? string.Empty;
}
