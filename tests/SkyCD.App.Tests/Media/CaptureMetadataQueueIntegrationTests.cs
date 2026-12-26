using System;
using System.Linq;
using System.Threading.Tasks;
using SkyCD.Core.Catalog.Persistence;
using Couchbase.Lite;
using DryIoc;
using SkyCD.Database.CouchbaseLite;
using SkyCD.Core.DependencyInjection;
using SkyCD.Documents;
using SkyCD.Documents.Collections;
using SkyCD.Documents.Repository;
using SkyCD.Presentation.MediaCache;
using KnownPropertyKeys = SkyCD.SDK.Database.Catalog.Properties.KnownPropertyKeys;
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

        var updates = new PropertiesCollection { [KnownPropertyKeys.TextExcerpt] = "Captured text" };
        MediaMetadataService.SaveCatalogProperties(catalog, entryId, updates);

        var stored = Assert.IsType<CatalogDocument>(catalog.Get(entryId));
        Assert.Equal("Renamed after capture", stored.Name);
        Assert.Equal("Keep this note", stored.Properties["user_note"]);
        Assert.Equal("Captured text", stored.Properties[KnownPropertyKeys.TextExcerpt]);
    }

    [Fact]
    public async Task EnqueueWhileWorkerIsExiting_RequestsAnotherDrain()
    {
        using var context = new TestContext();
        var drain = new CaptureMetadataDrain();
        var firstReadEmpty = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finishFirstPass = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = 0;
        var worker = drain.Request(async token =>
        {
            var entries = context.Queue.GetPending();
            if (++calls == 1)
            {
                Assert.Empty(entries);
                firstReadEmpty.SetResult();
                await finishFirstPass.Task.WaitAsync(token);
            }
            else
            {
                context.Queue.Remove(Assert.Single(entries).EntryId);
            }
        });

        try
        {
            await firstReadEmpty.Task.WaitAsync(TimeSpan.FromSeconds(5));
            context.Queue.Enqueue("late-entry", DateTimeOffset.UtcNow);
            Assert.Same(worker, drain.Request(_ => Task.CompletedTask));
            finishFirstPass.SetResult();

            await worker.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(2, calls);
            Assert.False(context.Queue.HasPending());
        }
        finally
        {
            drain.Stop();
        }
    }

    [Fact]
    public async Task Stop_DropsTheOldWakeUpAndAllowsANewWorker()
    {
        var drain = new CaptureMetadataDrain();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = 0;
        var first = drain.Request(async token =>
        {
            calls++;
            using var registration = token.Register(() => cancelled.TrySetResult());
            entered.TrySetResult();
            await finish.Task;
        });

        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Same(first, drain.Request(_ => Task.CompletedTask));
            drain.Stop();
            await cancelled.Task.WaitAsync(TimeSpan.FromSeconds(5));

            var next = drain.Request(_ => Task.CompletedTask);
            Assert.NotSame(first, next);
            await next.WaitAsync(TimeSpan.FromSeconds(5));
            finish.SetResult();
            await first.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(1, calls);
        }
        finally
        {
            finish.TrySetResult();
            drain.Stop();
        }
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
