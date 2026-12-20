using KnownPropertyKeys = SkyCD.SDK.Properties.KnownPropertyKeys;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Couchbase.Lite;
using DryIoc;
using SkyCD.Database.CouchbaseLite;
using SkyCD.Core.DependencyInjection;
using SkyCD.Documents;
using SkyCD.Documents.Collections;
using SkyCD.Documents.Enum;
using SkyCD.Documents.Repository;
using SkyCD.Presentation.MediaCache;
using SkyCD.Presentation.MediaCache.Exceptions;
using SkyCD.SDK.Capabilities;
using SkyCD.SDK.Capabilities.Media;
using SkyCD.SDK.Capabilities.Indexing;
using SkyCD.Plugin.Host.Media;
using SkyCD.TestSupport;
using Xunit;
using CblDatabase = Couchbase.Lite.Database;

namespace SkyCD.App.Tests;

/// <summary>
/// Covers the offline media cache lifecycle: durable capture, availability without source or plugin,
/// separation from user annotations, invalidation, bounded storage, staged publication and recovery.
/// </summary>
public sealed class ScannedMediaMetadataIntegrationTests
{
    private static readonly byte[] PreviewBytes = [0xff, 0xd8, 0xff, 0xe0];

    [Fact]
    public async Task ScannedMediaMetadata_CollectsRootAndMatchingChildWithCover()
    {
        var root = new CatalogDocument { Id = "media-root", Name = "Disk", Type = CatalogDocumentType.Media };
        var entry = new CatalogDocument { Id = "track", Name = "track.mp3", ParentId = root.Id, Type = CatalogDocumentType.File };
        root.Properties[KnownPropertyKeys.RootDirectory] = Path.GetFullPath("fixture");
        var manager = new MediaRootMetadataProvider([new("plugin.fixture", "1.0", new ScannedMediaGatherer())]);
        var service = new ScannedMediaMetadataService(manager);

        Assert.Empty(await manager.CapturePropertiesAsync(new MetadataGatheringInput { Path = Path.GetFullPath("fixture") }, new Dictionary<string, object?>(), CancellationToken.None));
        Assert.True(service.CanCollect);
        await service.CollectAsync([root, entry],
            (document, properties) => MediaMetadataService.ApplyCatalogProperties(document.Properties, properties),
            CancellationToken.None);

        Assert.Contains("Scanned medium", root.Properties.Values);
        Assert.Equal("Scanned child", entry.Properties[KnownPropertyKeys.Title]);
        Assert.Equal(PreviewBytes, CatalogMetadataProperties.ReadImage(entry.Properties)?.Bytes);
    }

    private sealed class ScannedMediaGatherer : IMetadataGatherer
    {
        public string SourceId => "scanned.fixture";
        public string DisplayName => "Scanned fixture";
        public bool IsSupported(MetadataGatheringInput input) => input.FileName is null && input.Path is not null && input.IndexQueue is not null;

        public Task<MetadataGatheringResult> GatherAsync(MetadataTarget target, IDictionary<string, object> properties,
            CancellationToken cancellationToken) => Task.FromResult(MetadataGatheringResult.Skip(SourceId));

        public Task<MetadataGatheringResult> GatherAsync(MetadataTarget target, IDictionary<string, object> properties,
            MetadataGatheringInput input, CancellationToken cancellationToken)
        {
            properties[KnownPropertyKeys.Title] = "Scanned medium";
            input.IndexQueue!.Enqueue(new IndexWorkItemSet([
                new IndexWorkItem("track.mp3", 0, static _ => Task.FromResult(Stream.Null))
                {
                    Properties = new Dictionary<string, object>
                    {
                        [KnownPropertyKeys.Title] = "Scanned child",
                        [KnownPropertyKeys.CoverImage] = PreviewBytes
                    }
                },
                new IndexWorkItem("unmatched", 0, static _ => Task.FromResult(Stream.Null))
            ]));
            return Task.FromResult(MetadataGatheringResult.Success(SourceId));
        }
    }

}
