using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.SDK.Plugins;
using SkyCD.Plugin.Host.Catalog;
using Xunit;

namespace SkyCD.Plugin.Host.Tests;

public class CatalogImportExtensionManagerTests
{
    private static IReadOnlyList<CatalogEntry> Entries() =>
        [new CatalogEntry("1", "name", "a/b", null, CatalogEntryKind.File, 1, new Dictionary<string, string>())];

    [Fact]
    public async Task RunAsync_AggregatesWarningsAndSkipsNullAndIsolatesFailure()
    {
        var ok = new FakeImportCapability(new ImportOutcome(["warn-a"], 1));
        var none = new FakeImportCapability(null);
        var bad = new FakeImportCapability(throws: true);

        var manager = new CatalogImportExtensionManager([ok, none, bad]);
        var result = await manager.RunAsync(Entries(), TimeSpan.FromSeconds(1));

        Assert.Equal(new[] { "warn-a" }, result.Warnings.ToArray());
        Assert.Equal(1, result.AffectedEntries);
    }

    [Fact]
    public async Task RunAsync_TimesOutSlowPluginAndContinues()
    {
        var slow = new FakeImportCapability(new ImportOutcome(["late"], 99), delayMs: 5000);
        var fast = new FakeImportCapability(new ImportOutcome(["fast"], 2));

        var manager = new CatalogImportExtensionManager([slow, fast]);
        var result = await manager.RunAsync(Entries(), TimeSpan.FromMilliseconds(50));

        Assert.DoesNotContain("late", result.Warnings);
        Assert.Contains("fast", result.Warnings);
        Assert.Equal(2, result.AffectedEntries);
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
        var manager = new CatalogImportExtensionManager([slow, fast]);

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
            var run = Task.Run(() => manager.RunAsync(Entries(), TimeSpan.FromMilliseconds(250)));
            await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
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
            var run = manager.RunAsync(Entries(), Timeout.InfiniteTimeSpan, cancellation.Token);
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

    private sealed class CallbackImportCapability(Func<CancellationToken, Task<ImportOutcome?>> callback)
        : ICatalogImportPluginCapability
    {
        public Task<ImportOutcome?> OnEntriesImportedAsync(
            IReadOnlyList<CatalogEntry> entries, CancellationToken cancellationToken = default) =>
            callback(cancellationToken);
    }

    private sealed class FakeImportCapability(ImportOutcome? outcome = null, int delayMs = 0, bool throws = false)
        : ICatalogImportPluginCapability
    {
        public async Task<ImportOutcome?> OnEntriesImportedAsync(
            IReadOnlyList<CatalogEntry> entries, CancellationToken cancellationToken = default)
        {
            if (delayMs > 0)
            {
                await Task.Delay(delayMs, cancellationToken).ConfigureAwait(false);
            }

            if (throws)
            {
                throw new InvalidOperationException("boom");
            }

            return outcome;
        }
    }
}
