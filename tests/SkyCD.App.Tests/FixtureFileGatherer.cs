using SkyCD.TestSupport;
using SkyCD.Plugin.Host.Media;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Scanning.Metadata.Gathering;

namespace SkyCD.App.Tests;

internal abstract class FixtureFileGatherer : IMetadataGathererCapability
{
    public string SourceId => FileOutput.SchemaId;
    public string DisplayName => SourceId;
    public abstract TestFileGathererOptions FileOutput { get; }
    public IReadOnlyList<string> SupportedExtensions => FileOutput.Extensions;
    public IReadOnlyList<string> SupportedContentTypes => FileOutput.ContentTypes;
    public int GatheringPriority => FileOutput.Priority;
    public bool IsOptIn => FileOutput.IsOptIn;

    public bool IsSupported(MetadataGatheringInput input) =>
        input.MatchesFile(SupportedExtensions, SupportedContentTypes);

    public abstract Task<MetadataGatheringResult> GatherAsync(MetadataGatheringInput input, IDictionary<string, object> properties,
            CancellationToken cancellationToken);

    protected MetadataGatheringResult Publish(IDictionary<string, object> properties, params (string Key, object Value)[] values)
    {
        foreach (var (key, value) in values)
            properties[key] = value;

        return MetadataGatheringResult.Success(SourceId);
    }
}
