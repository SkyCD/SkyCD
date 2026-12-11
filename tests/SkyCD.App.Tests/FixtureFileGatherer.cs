using SkyCD.Plugin.Host.Media;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Capabilities.Media;

namespace SkyCD.App.Tests;

internal abstract class FixtureFileGatherer : IMetadataGatherer
{
    public string SourceId => FileOutput.SchemaId;
    public string DisplayName => SourceId;
    public MetadataGatheringScope Scopes => MetadataGatheringScope.File;
    public abstract FileMetadataOutput FileOutput { get; }
    public IReadOnlyList<string> SupportedExtensions => FileOutput.Extensions;
    public IReadOnlyList<string> SupportedContentTypes => FileOutput.ContentTypes;
    public int GatheringPriority => FileOutput.Priority;
    public bool IsOptIn => FileOutput.IsOptIn;
    public string OutputSchemaId => FileOutput.SchemaId;
    public int OutputSchemaVersion => FileOutput.SchemaVersion;
    public IReadOnlyList<string> OutputPropertyKeys => FileOutput.PropertyKeys;
    public IReadOnlyDictionary<string, string>? OutputUnits => FileOutput.Units;

    public bool IsSupported(MetadataTarget target, MetadataGatheringInput input, IDictionary<string, object> properties) =>
        input.FileName is not null;

    public Task<MetadataGatheringResult> GatherAsync(MetadataTarget target, IDictionary<string, object> properties,
        CancellationToken token) => Task.FromResult(MetadataGatheringResult.Skip(SourceId));

    public abstract Task<MetadataGatheringResult> GatherAsync(MetadataTarget target, IDictionary<string, object> properties,
        MetadataGatheringInput input, CancellationToken cancellationToken);

    protected MetadataGatheringResult Publish(IDictionary<string, object> properties, params (string Key, object Value)[] values)
    {
        foreach (var (key, value) in values)
            properties[key] = value;

        return MetadataGatheringResult.Success(SourceId);
    }
}
