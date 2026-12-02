using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Documents;
using SkyCD.Documents.Collections;
using SkyCD.Documents.Enum;
using SkyCD.Presentation.MediaCache;
using SkyCD.SDK.Capabilities.Indexing;
using SkyCD.SDK.Capabilities.Media;
using SkyCD.Plugin.Host.Indexing;
using SkyCD.Plugin.Host.Media;
using SkyCD.TestSupport;
using Xunit;

namespace SkyCD.App.Tests;

public sealed class ArchiveMetadataFailureProgressTests : IDisposable
{
    private readonly TestWorkspace workspace = new();

    public void Dispose() => workspace.Dispose();

    [Fact]
    public async Task CollectAsync_ReportsFailedArchiveMemberAndPreservesSuccessfulMemberCache()
    {
        var archivePath = Path.Combine(workspace.Root, "partial.zip");
        File.WriteAllBytes(archivePath, [1, 2, 3, 4]);
        var entry = new CatalogDocument
        {
            Id = "archive-1",
            Name = "partial.zip",
            ParentId = "library",
            Type = CatalogDocumentType.File,
            Size = new FileInfo(archivePath).Length,
            Properties = new PropertiesCollection
            {
                [MediaMetadataService.SourcePathPropertyKey] = archivePath,
                ["LastWriteTime"] = File.GetLastWriteTimeUtc(archivePath).ToString("O")
            }
        };
        var media = new MediaExtensionManager([
            new MediaProvider("fixture.text", "1.0.0", new TextCapability())
        ]);
        var sequence = new IndexWorkItemSequence(media, [new ArchiveWorkItemProvider()]);
        using var store = new InMemoryMediaCacheStore();
        var service = new MediaMetadataService(media, store, workItems: sequence);

        var outcome = await service.CollectAsync(entry, [entry]);

        Assert.Equal(MediaMetadataSkipReason.Failed, outcome.SkipReason);
        Assert.True(outcome.Stored);
        Assert.Contains("partial.zip", outcome.FailureReason);
        Assert.Contains("broken.txt", outcome.FailureReason);
        Assert.Contains("synthetic metadata failure", outcome.FailureReason);
        var record = Assert.Single(store.GetRecordsForEntry(entry.Id));
        Assert.Equal(MediaCacheRecordState.Captured, record.State);
        Assert.Equal("readable", Assert.Single(record.Metadata).Text);
    }

    private sealed class ArchiveWorkItemProvider : IIndexWorkItemProvider
    {
        public Task<IndexWorkItemSet> GetWorkItemsAsync(IndexWorkItemRequest request,
            CancellationToken cancellationToken) => Task.FromResult(new IndexWorkItemSet([
                new IndexWorkItem("readable.txt", 4,
                    _ => Task.FromResult<Stream>(new MemoryStream([1, 2, 3, 4])), null),
                new IndexWorkItem("broken.txt", 7,
                    _ => Task.FromResult<Stream>(new MemoryStream([1, 2, 3, 4, 5, 6, 7])), null)
            ], () => ValueTask.CompletedTask));
    }

    private sealed class TextCapability : IMediaMetadataCapability
    {
        public MediaDescriptor Descriptor { get; } = new([".txt"], [],
            new MediaMetadataSchema("fixture.text", 1, [new MediaMetadataField("text", MediaMetadataType.Text)]));

        public async Task<MediaExtractionResult> ExtractAsync(MediaItem item, IMediaSource source,
            IProgress<MediaProgress>? progress, CancellationToken cancellationToken)
        {
            await source.ReadAsync(0, (int)item.Length, cancellationToken);
            if (item.Length == 7)
            {
                throw new InvalidOperationException("synthetic metadata failure");
            }

            return new MediaExtractionResult([
                new MediaMetadataValue("text", MediaMetadataType.Text, Text: "readable")
            ]);
        }
    }
}
