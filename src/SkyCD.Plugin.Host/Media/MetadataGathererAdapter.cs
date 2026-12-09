using System;
using System.Collections.Generic;
using System.Linq;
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
        using var input = file is null ? new MetadataGatheringInput() : new MetadataGatheringInput(file.Source)
        {
            FileName = request.FilePath is { Length: > 0 } filePath ? System.IO.Path.GetFileName(filePath) : null
        };
        var properties = MetadataProperties.FromStrings(request.Properties);
        var published = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = await MetadataGathererInput.GatherAsync(gatherer, target, properties, cancellationToken, input, published,
            ("Language", request.Language), ("Query", target.Kind == MetadataTargetKind.Url ? request.Query : null),
            ("ContentType", file?.ContentType), ("Length", file?.Source.CanSeek == true ? file.Source.Length : null))
            .ConfigureAwait(false);
        if (result is null)
            return OnlineMetadataResult.Success(SourceId, null, new Dictionary<string, string>());

        if (!result.Succeeded)
            return OnlineMetadataResult.Failure(result.SourceId, result.SourceUrl, result.Error);

        request.Properties.Clear();
        foreach (var (key, value) in MetadataProperties.ToStrings(properties)) request.Properties[key] = value;
        var facts = MetadataProperties.ToStrings(properties.Where(pair => published.Contains(pair.Key)));
        return OnlineMetadataResult.Success(result.SourceId, result.SourceUrl, facts);
    }
}
