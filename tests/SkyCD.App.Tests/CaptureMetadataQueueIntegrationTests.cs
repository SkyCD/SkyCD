using System;
using System.Linq;
using Couchbase.Lite;
using DryIoc;
using SkyCD.Database.CouchbaseLite;
using SkyCD.Core.DependencyInjection;
using SkyCD.Documents;
using SkyCD.Documents.Collections;
using SkyCD.Documents.Repository;
using SkyCD.Presentation.MediaCache;
using KnownPropertyKeys = SkyCD.SDK.Properties.KnownPropertyKeys;
using SkyCD.TestSupport;
using Xunit;

namespace SkyCD.App.Tests;

public sealed class CaptureMetadataQueueIntegrationTests : IDisposable
{
    private readonly AppDataSandbox sandbox = new();

    public void Dispose() => sandbox.Dispose();

    [Fact]
    public void Enqueue_KeepsOneMarkerPerEntryId()
    {
        using var context = new TestContext();
        var first = DateTimeOffset.UtcNow;

        context.Queue.Enqueue("entry-1", first);
        context.Queue.Enqueue("entry-1", first.AddMinutes(5));

        var pending = Assert.Single(context.Queue.GetPending());
        Assert.Equal("entry-1", pending.EntryId);
        Assert.Equal(first, pending.EnqueuedAtUtc);
        Assert.Equal(0, pending.Attempts);
    }

    [Fact]
    public void Pending_DrainsOldestFirst()
    {
        using var context = new TestContext();
        var earliest = DateTimeOffset.UtcNow.AddMinutes(-3);
        context.Queue.Enqueue("entry-new", earliest.AddMinutes(2));
        context.Queue.Enqueue("entry-old", earliest);
        context.Queue.Enqueue("entry-mid", earliest.AddMinutes(1));

        Assert.Equal(
            ["entry-old", "entry-mid", "entry-new"],
            context.Queue.GetPending().Select(item => item.EntryId));
    }

    [Fact]
    public void RecordAttempt_CountsRetriesAndRemoveClearsTheMarker()
    {
        using var context = new TestContext();
        context.Queue.Enqueue("entry-1", DateTimeOffset.UtcNow);

        context.Queue.RecordAttempt("entry-1");
        context.Queue.RecordAttempt("entry-1");
        Assert.Equal(2, Assert.Single(context.Queue.GetPending()).Attempts);

        context.Queue.Remove("entry-1");
        Assert.Empty(context.Queue.GetPending());
        Assert.False(context.Queue.HasPending());
    }

    [Fact]
    public void Queue_SurvivesAReopenedRepository()
    {
        using var context = new TestContext();
        context.Queue.Enqueue("entry-1", DateTimeOffset.UtcNow);

        var reopened = (CaptureMetadataQueueRepository)context.Repositories.For<CaptureMetadataQueueDocument>();

        Assert.Equal("entry-1", Assert.Single(reopened.GetPending()).EntryId);
    }

    [Fact]
    public void SaveCatalogProperties_MergesPluginOutputIntoCurrentEntry()
    {
        using var context = new TestContext();
        var catalog = (CatalogDocumentRepository)context.Repositories.For<CatalogDocument>();
        const string entryId = "entry-1";
        catalog.Save(entryId, new CatalogDocument
        {
            Id = entryId,
            Name = "Renamed after capture",
            Properties = new PropertiesCollection { ["user_note"] = "Keep this note" }
        });

        var outcome = new MediaMetadataOutcome(entryId, true, MediaMetadataSkipReason.None, null)
        {
            CatalogProperties = new PropertiesCollection { [KnownPropertyKeys.TextExcerpt] = "Captured text" }
        };
        MediaMetadataService.SaveCatalogProperties(catalog, outcome);

        var stored = Assert.IsType<CatalogDocument>(catalog.Get(entryId));
        Assert.Equal("Renamed after capture", stored.Name);
        Assert.Equal("Keep this note", stored.Properties["user_note"]);
        Assert.Equal("Captured text", stored.Properties[KnownPropertyKeys.TextExcerpt]);
    }

    private sealed class TestContext : IDisposable
    {
        private readonly Container container = new();

        public TestContext()
        {
            new CouchbaseServiceRegistrator().RegisterServices(container);
            Repositories = container.Resolve<RepositoryManager>();
            Queue = (CaptureMetadataQueueRepository)Repositories.For<CaptureMetadataQueueDocument>();
        }

        public RepositoryManager Repositories { get; }

        public CaptureMetadataQueueRepository Queue { get; }

        public void Dispose()
        {
            try
            {
                container.Resolve<DatabaseManager>().GetDatabase().Close();
            }
            catch (Exception exception) when (exception is CouchbaseException or InvalidOperationException)
            {
                // Already closed by the test.
            }

            container.Dispose();
        }
    }
}
