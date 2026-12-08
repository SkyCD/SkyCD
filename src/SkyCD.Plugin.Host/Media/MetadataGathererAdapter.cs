using System.Collections.Generic;
using System.Globalization;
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
        var target = request.Url is { Length: > 0 } url ? MetadataTarget.Url(url)
            : request.Query is { Length: > 0 } query ? MetadataTarget.Text(query)
            : request.FilePath is { Length: > 0 } path ? MetadataTarget.FilePath(path)
            : MetadataTarget.Text(string.Empty);
        var file = request.File;
        var result = await MetadataGathererInput.GatherAsync(gatherer, target, request.Properties, cancellationToken,
            new MetadataGatheringInput(),
            ("Language", request.Language), ("Query", target.Kind == MetadataTargetKind.Url ? request.Query : null),
            ("ContentType", file?.ContentType), ("Length", file?.Source.Length.ToString(CultureInfo.InvariantCulture)))
            .ConfigureAwait(false);
        if (result is null)
            return OnlineMetadataResult.Success(SourceId, null, new Dictionary<string, string>());

        return result.Succeeded
            ? OnlineMetadataResult.Success(result.SourceId, result.SourceUrl, result.Facts)
            : OnlineMetadataResult.Failure(result.SourceId, result.SourceUrl, result.Error);
    }
}
