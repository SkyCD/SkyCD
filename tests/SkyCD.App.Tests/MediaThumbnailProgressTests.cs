using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.SDK.Capabilities.Sources;
using SkyCD.SDK.Capabilities.Sources.Exceptions;
using KnownPropertyKeys = SkyCD.SDK.Properties.KnownPropertyKeys;
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Documents;
using SkyCD.Documents.Collections;
using SkyCD.Documents.Enum;
using SkyCD.Presentation.MediaCache;
using SkyCD.SDK.Capabilities;
using SkyCD.SDK.Capabilities.Media;
using SkyCD.Plugin.Host.Media;
using SkyCD.TestSupport;
using Xunit;
using SkyCD.SDK.Models;

namespace SkyCD.App.Tests;

/// <summary>
/// Issue #944: extraction reports each freshly produced preview artifact once, so the adding progress
/// window can show the newest thumbnail while the add is still running.
/// </summary>
public sealed class MediaThumbnailProgressTests : IDisposable
{
    private const string EntryId = "file-thumb-1";
    private const string MediaRootId = "media-thumb-root";

    private static readonly byte[] ThumbnailBytes = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    private readonly TestWorkspace workspace = new();

    private readonly string sourcePath;
    private readonly CatalogDocument root;
    private readonly CatalogDocument entry;

    private string sourceDirectory => workspace.Root;

    public MediaThumbnailProgressTests()
    {
        sourcePath = Path.Combine(sourceDirectory, "poster.mp4");
        File.WriteAllBytes(sourcePath, new byte[64]);

        root = new CatalogDocument
        {
            Id = MediaRootId,
            Name = "Media",
            ParentId = "library",
            Type = CatalogDocumentType.Media
        };
        entry = new CatalogDocument
        {
            Id = EntryId,
            Name = "poster.mp4",
            ParentId = root.Id,
            Type = CatalogDocumentType.File,
            Size = 64,
            Properties = new PropertiesCollection
            {
                [KnownPropertyKeys.FullName] = sourcePath,
                [KnownPropertyKeys.LastWriteTime] = File.GetLastWriteTimeUtc(sourcePath).ToString("O")
            }
        };
    }

    public void Dispose()
    {
        workspace.Dispose();
    }

    [Fact]
    public async Task PreviewKeepsCoverAndThumbnailAndUsesEachForItsSurface()
    {
        var provider = new PreviewCapability { HasCover = true };
        var service = new MediaMetadataService(new MediaExtensionManager([
            new MediaProvider("plugin.preview", "1.0.0", provider)
        ]));

        Assert.True((await service.CollectAsync(entry, Catalog)).Stored);

        var resolver = new MediaPreviewResolver();
        Assert.Equal(entry.Properties[KnownPropertyKeys.CoverImage], resolver.Resolve(entry).ImageBytes);
        Assert.Equal(entry.Properties[KnownPropertyKeys.Thumbnail], resolver.ResolveThumbnail(entry)?.ImageBytes);
    }

    [Fact]
    public async Task CollectAsync_ReportsAtMostOneThumbnailPerEntry()
    {
        var service = new MediaMetadataService(new MediaExtensionManager([
            new MediaProvider("plugin.preview", "1.0.0", new PreviewCapability()),
            new MediaProvider("plugin.tags", "1.0.0", new PreviewCapability { SchemaId = "fake.tags" }),
            new MediaProvider("plugin.audio", "1.0.0", new MetadataOnlyCapability())
        ]));
        Assert.True(service.CanCollect);

        var reported = new List<MediaThumbnail>();
        var firstReport = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var outcome = await service.CollectAsync(entry, Catalog,
            thumbnailProgress: new SyncProgress<MediaThumbnail>(thumbnail =>
            {
                reported.Add(thumbnail);
                firstReport.TrySetResult();
            }));

        Assert.True(outcome.Stored);
        await firstReport.Task.WaitAsync(TimeSpan.FromSeconds(10));
        var thumbnail = Assert.Single(reported);
        Assert.Equal("poster.mp4", thumbnail.Name);
        Assert.Equal(ThumbnailBytes, thumbnail.Data);
    }

    [Fact]
    public async Task CollectAsync_StoresPreviewInCatalogProperties()
    {
        var service = new MediaMetadataService(new MediaExtensionManager([
            new MediaProvider("plugin.preview", "1.0.0", new PreviewCapability())
        ]));

        Assert.True(service.CanCollect);
        Assert.True((await service.CollectAsync(entry, Catalog)).Stored);
        var resolver = new MediaPreviewResolver();
        Assert.Equal(ThumbnailBytes, resolver.Resolve(entry).ImageBytes);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CollectAsync_TriesTheNextFileSourceWhenTheFirstDeclines(bool secondSourceOwnsFile)
    {
        var firstSource = new ManualFileSource(providesFile: false);
        var secondSource = new ManualFileSource(providesFile: secondSourceOwnsFile);
        var service = new MediaMetadataService(new MediaExtensionManager([
            new MediaProvider("plugin.pdf.preview", "1.0.0", new PreviewCapability
            {
                Extension = ".pdf"
            })
        ]), fileSources: [firstSource, secondSource]);
        var manual = new CatalogDocument
        {
            Id = "manual",
            Name = "manual.pdf",
            Type = CatalogDocumentType.File
        };

        var outcome = await service.CollectAsync(manual, [manual]);

        Assert.Equal(1, firstSource.Opens);
        Assert.Equal(1, secondSource.Opens);
        Assert.Equal(secondSourceOwnsFile, outcome.Stored);
        Assert.False(manual.Properties.ContainsKey(KnownPropertyKeys.FullName));
        if (!secondSourceOwnsFile)
        {
            Assert.Equal(MediaMetadataSkipReason.NoSourcePath, outcome.SkipReason);
            return;
        }

        var resolver = new MediaPreviewResolver();
        var preview = resolver.Resolve(manual);
        Assert.Equal(ThumbnailBytes, preview.ImageBytes);
    }

    [Fact]
    public async Task CollectAsync_ReportsNothingWhenNoPreviewIsProduced()
    {
        var service = new MediaMetadataService(
            new MediaExtensionManager([new MediaProvider("plugin.audio", "1.0.0", new MetadataOnlyCapability())]));

        var reported = new List<MediaThumbnail>();

        await service.CollectAsync(entry, Catalog,
            thumbnailProgress: new SyncProgress<MediaThumbnail>(reported.Add));

        Assert.Empty(reported);
    }

    [Fact]
    public async Task CollectAsync_DoesNotOpenARemoteSourceWithoutConsumers()
    {
        var source = new ManualFileSource(true);
        var service = new MediaMetadataService(new MediaExtensionManager([]), fileSources: [source]);
        var file = new CatalogDocument
        {
            Id = "remote",
            Name = "remote.mp4",
            Type = CatalogDocumentType.File,
            Size = 64
        };

        Assert.False(service.CanTryRemoteInspection(file));
        var result = await service.CollectAsync(file, [file]);

        Assert.Equal(MediaMetadataSkipReason.NoProvider, result.SkipReason);
        Assert.Equal(0, source.Opens);
    }

    private IReadOnlyList<CatalogDocument> Catalog => [root, entry];

    private static Task<Stream> OpenSource(CancellationToken cancellationToken) =>
        Task.FromResult<Stream>(new MemoryStream(new byte[64]));

    private sealed class SyncProgress<T>(Action<T> handler) : IProgress<T>
    {
        public void Report(T value) => handler(value);
    }

    private sealed class PreviewCapability : FixtureFileGatherer
    {
        public string SchemaId { get; init; } = "fake.preview";
        public string Extension { get; init; } = ".mp4";
        public bool HasCover { get; init; }

        public override TestFileGathererOptions FileOutput => new TestFileGathererOptions(SchemaId, 1)
        {
            Extensions = [Extension]
        };

        public override Task<MetadataGatheringResult> GatherAsync(MetadataTarget target,
            IDictionary<string, object> properties, MetadataGatheringInput input, CancellationToken cancellationToken) =>
            Task.FromResult(HasCover
                ? Publish(properties,
                    (KnownPropertyKeys.Thumbnail, ThumbnailBytes),
                    (KnownPropertyKeys.CoverImage, new byte[] { 255, 216, 255 }))
                : Publish(properties,
                    (KnownPropertyKeys.Thumbnail, ThumbnailBytes)));
    }

    private sealed class ManualFileSource(bool providesFile) : ICatalogFileSource
    {
        public int Opens { get; private set; }

        public Task<Stream> OpenCatalogItemAsStreamAsync(CatalogItem file, CancellationToken cancellationToken)
        {
            Opens++;
            Assert.Equal("application/pdf", file.Properties[KnownPropertyKeys.MimeType]);
            return providesFile
                ? Task.FromResult<Stream>(new MemoryStream(new byte[64]))
                : Task.FromException<Stream>(new CatalogFileSourceNotSupportedException(file.Name));
        }
    }

    private sealed class MetadataOnlyCapability : FixtureFileGatherer
    {
        public override TestFileGathererOptions FileOutput => new TestFileGathererOptions("fake.audio", 1) { Extensions = [".mp4"] };

        public override Task<MetadataGatheringResult> GatherAsync(MetadataTarget target,
            IDictionary<string, object> properties, MetadataGatheringInput input, CancellationToken cancellationToken) =>
            Task.FromResult(Publish(properties, ("Title", "Poster")));
    }
}
