using KnownPropertyKeys = SkyCD.SDK.Properties.KnownPropertyKeys;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Capabilities.Media;

namespace SkyCD.Plugin.Host.Media;

internal static class OnlineMetadataLookup
{
    internal static async Task<CatalogOnlineMetadataResult?> FetchAsync(IMetadataGatherer gatherer, MetadataTarget target,
        string language, MetadataGatheringInput? file, PropertiesCollectionSnapshot snapshot, CancellationToken cancellationToken)
    {
        var mimeType = MetadataGathererInput.Prepare(snapshot, cancellationToken,
            ("Language", language), (KnownPropertyKeys.MimeType, file?.MimeType),
            ("Length", file?.Stream.CanSeek == true ? file.Stream.Length : null));
        var location = target.Kind is MetadataTargetKind.FilePath or MetadataTargetKind.Url ? target.Value : null;
        using var input = file is null
            ? new MetadataGatheringInput { Path = location, MimeType = mimeType }
            : new MetadataGatheringInput(file.Stream)
            {
                Path = file.Path ?? location,
                MimeType = mimeType,
                FileName = file.FileName
            };
        var result = await MetadataGathererInput.GatherAsync(gatherer, target, snapshot, cancellationToken, input)
            .ConfigureAwait(false);
        if (result is null) return null;

        var facts = ReadPublished(snapshot);
        return CatalogOnlineMetadataResult.Success(result.SourceId, result.SourceUrl, facts);
    }

    internal static Dictionary<string, string> ReadPublished(PropertiesCollectionSnapshot snapshot) =>
        MetadataPropertyText.ToStrings(snapshot.ReadWrites());
}
