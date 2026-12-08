using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Capabilities.Media;

namespace SkyCD.Plugin.Host.Media;

internal sealed class MetadataGathererAdapter(IMetadataGatherer gatherer) : IOnlineMetadataSourceCapability
{
    public string SourceId => gatherer.SourceId;
    public string DisplayName => gatherer.DisplayName;
    public IReadOnlyList<string> KnownHosts => gatherer.KnownHosts;

    public async Task<OnlineMetadataResult> FetchAsync(OnlineMetadataRequest request,
        CancellationToken cancellationToken)
    {
        var input = new MetadataRequest(request.Query, request.Url, request.Language)
        {
            Properties = request.Properties,
            File = request.File is { } file ? new MetadataFile(file.ContentType, file.Source) : null
        };
        var result = await gatherer.GatherAsync(input, cancellationToken).ConfigureAwait(false);
        return result.Succeeded
            ? OnlineMetadataResult.Success(result.SourceId, result.SourceUrl, result.Facts)
            : OnlineMetadataResult.Failure(result.SourceId, result.SourceUrl, result.Error);
    }
}
