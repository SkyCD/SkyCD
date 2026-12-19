using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.SDK.Plugins;
using SkyCD.Plugin.Host.Catalog;
using Xunit;

namespace SkyCD.Plugin.Host.Tests;

public class CatalogImportExtensionManagerTests
{
    private const string CatalogId = "catalog-test";
    private static readonly IReadOnlyDictionary<string, JsonElement> NoMetadata =
        new Dictionary<string, JsonElement>();

    private static IReadOnlyList<CatalogRecord> Entries() =>
        [new CatalogRecord("1", "name", CatalogRecordKind.File) { Path = "a/b", Size = 1 }];

    [Fact]
    public async Task RunAsync_AggregatesWarningsAndSkipsNullAndIsolatesFailure()
    {
        var ok = new FakeImportCapability(new ImportOutcome(["warn-a"], 1));
        var none = new FakeImportCapability(null);
        var bad = new FakeImportCapability(throws: true);

        var manager = new CatalogImportExtensionManager([ok, none, bad]);
        var result = await manager.RunAsync(Entries(), NoMetadata, CatalogId, Timeout.InfiniteTimeSpan);

        Assert.Equal(new[] { "warn-a" }, result.Warnings.ToArray());
        Assert.Equal(1, result.AffectedEntries);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RunAsync_ContinuesWhileNonCooperativeHookIsStillRunning(bool blocksBeforeReturningTask)
    {
        var pending = new TaskCompletionSource<ImportOutcome?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var reported = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var slow = new CallbackImportCapability(_ =>
        {
            started.SetResult();
            return blocksBeforeReturningTask
                ? Task.FromResult(pending.Task.GetAwaiter().GetResult())
                : pending.Task;
        });
        var fast = new FakeImportCapability(new ImportOutcome(["fast"], 2));
        var clock = new ManualTimeoutProvider();
        var manager = new CatalogImportExtensionManager([slow, fast], clock);

        void Capture(PluginFailure failure)
        {
            if (failure.Operation == "import")
            {
                reported.TrySetResult();
            }
        }

        PluginFailure.Reported += Capture;
        try
        {
            var run = Task.Run(() => manager.RunAsync(Entries(), NoMetadata, CatalogId, TimeSpan.FromSeconds(30)));
            await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.True(clock.FirstTimer!.Change(TimeSpan.Zero, Timeout.InfiniteTimeSpan));
            var result = await run.WaitAsync(TimeSpan.FromSeconds(5));

            Assert.False(pending.Task.IsCompleted);
            Assert.True(reported.Task.IsCompleted);
            Assert.Equal(["fast"], result.Warnings);
            Assert.Equal(2, result.AffectedEntries);
        }
        finally
        {
            PluginFailure.Reported -= Capture;
            pending.TrySetResult(new ImportOutcome(["late"], 99));
        }
    }

    [Fact]
    public async Task RunAsync_CallerCancellationStopsWaitingAndSkipsSubsequentHooks()
    {
        using var cancellation = new CancellationTokenSource();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var pending = new TaskCompletionSource<ImportOutcome?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var followingCalls = 0;
        var slow = new CallbackImportCapability(_ =>
        {
            started.SetResult();
            return pending.Task;
        });
        var following = new CallbackImportCapability(_ =>
        {
            Interlocked.Increment(ref followingCalls);
            return Task.FromResult<ImportOutcome?>(null);
        });
        var manager = new CatalogImportExtensionManager([slow, following]);
        try
        {
            var run = manager.RunAsync(Entries(), NoMetadata, CatalogId, Timeout.InfiniteTimeSpan, cancellation.Token);
            await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            cancellation.Cancel();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run.WaitAsync(TimeSpan.FromSeconds(5)));
            Assert.False(pending.Task.IsCompleted);
            Assert.Equal(0, followingCalls);
        }
        finally
        {
            pending.TrySetResult(null);
        }
    }

    [Fact]
    public async Task RunAsync_PassesMetadataAndCatalogIdToCatalogHook()
    {
        using var document = JsonDocument.Parse("""{"sample":true}""");
        IReadOnlyDictionary<string, JsonElement> metadata = new Dictionary<string, JsonElement>
        {
            ["sample"] = document.RootElement.Clone()
        };
        string? seenCatalogId = null;
        IReadOnlyDictionary<string, JsonElement>? seenMetadata = null;
        var capability = new CatalogImportCapability((entries, sections, catalogId, _) =>
        {
            seenCatalogId = catalogId;
            seenMetadata = sections;
            return Task.FromResult<ImportOutcome?>(new ImportOutcome([], entries.Count));
        });
        var manager = new CatalogImportExtensionManager([capability]);

        var result = await manager.RunAsync(Entries(), metadata, CatalogId, Timeout.InfiniteTimeSpan);

        Assert.Equal(CatalogId, seenCatalogId);
        Assert.Same(metadata, seenMetadata);
        Assert.Equal(1, result.AffectedEntries);
    }

    private sealed class CatalogImportCapability(
        Func<IReadOnlyList<CatalogRecord>, IReadOnlyDictionary<string, JsonElement>, string, CancellationToken,
            Task<ImportOutcome?>> callback) : ICatalogImportPluginCapability
    {
        public Task<ImportOutcome?> OnCatalogImportedAsync(
            IReadOnlyList<CatalogRecord> entries,
            IReadOnlyDictionary<string, JsonElement> metadata,
            string catalogId,
            CancellationToken cancellationToken = default) =>
            callback(entries, metadata, catalogId, cancellationToken);
    }

    private sealed class CallbackImportCapability(Func<CancellationToken, Task<ImportOutcome?>> callback)
        : ICatalogImportPluginCapability
    {
        public Task<ImportOutcome?> OnCatalogImportedAsync(
            IReadOnlyList<CatalogRecord> entries,
            IReadOnlyDictionary<string, JsonElement> metadata,
            string catalogId,
            CancellationToken cancellationToken = default) =>
            callback(cancellationToken);
    }

    private sealed class ManualTimeoutProvider : TimeProvider
    {
        public ITimer? FirstTimer { get; private set; }

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            // Each hook gets its own timer. Only the test can arm the first hook's timeout.
            var timer = base.CreateTimer(callback, state, Timeout.InfiniteTimeSpan, period);
            FirstTimer ??= timer;
            return timer;
        }
    }

    private sealed class FakeImportCapability(ImportOutcome? outcome = null, bool throws = false)
        : ICatalogImportPluginCapability
    {
        public Task<ImportOutcome?> OnCatalogImportedAsync(
            IReadOnlyList<CatalogRecord> entries,
            IReadOnlyDictionary<string, JsonElement> metadata,
            string catalogId,
            CancellationToken cancellationToken = default)
        {
            if (throws)
            {
                throw new InvalidOperationException("boom");
            }

            return Task.FromResult(outcome);
        }
    }
}
