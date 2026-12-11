using KnownPropertyKeys = SkyCD.SDK.Capabilities.Properties.KnownPropertyKeys;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Capabilities.Media;

namespace SkyCD.Plugin.Host.Media;

internal static class OnlineMetadataLookup
{
    internal static async Task<OnlineMetadataResult?> FetchAsync(IMetadataGatherer gatherer, OnlineMetadataRequest request,
        PropertiesCollectionSnapshot snapshot, CancellationToken cancellationToken)
    {
        var target = request.Url is { Length: > 0 } url ? MetadataTarget.Url(url)
            : request.Query is { Length: > 0 } query ? MetadataTarget.Text(query)
            : request.FilePath is { Length: > 0 } path ? MetadataTarget.FilePath(path)
            : MetadataTarget.Text(string.Empty);
        var file = request.File;
        var mimeType = MetadataGathererInput.Prepare(snapshot, cancellationToken,
            ("Language", request.Language), ("Query", target.Kind == MetadataTargetKind.Url ? request.Query : null),
            (KnownPropertyKeys.MimeType, file?.ContentType), ("Length", file?.Source.CanSeek == true ? file.Source.Length : null));
        var location = target.Kind is MetadataTargetKind.FilePath or MetadataTargetKind.Url ? target.Value : null;
        using var input = file is null
            ? new MetadataGatheringInput { Path = location, MimeType = mimeType }
            : new MetadataGatheringInput(file.Source)
            {
                Path = location,
                MimeType = mimeType,
                FileName = request.FilePath is { Length: > 0 } pathToFile ? System.IO.Path.GetFileName(pathToFile) : null
            };
        var result = await MetadataGathererInput.GatherAsync(gatherer, target, snapshot, cancellationToken, input)
            .ConfigureAwait(false);
        if (result is null) return null;

        var facts = ReadPublished(snapshot);
        return OnlineMetadataResult.Success(result.SourceId, result.SourceUrl, facts);
    }

    internal static Dictionary<string, string> ReadPublished(PropertiesCollectionSnapshot snapshot) =>
        MetadataPropertyText.ToStrings(snapshot.ReadWrites());
}
