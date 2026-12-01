using System;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Plugin.Host.Modal;
using SkyCD.SDK.Capabilities.Modal;
using Xunit;

namespace SkyCD.Plugin.Host.Tests;

public sealed class ModalExtensionManagerTests
{
    [Theory]
    [InlineData(false, true, null, null)]
    [InlineData(false, false, "The plugin could not export.", "The plugin could not export.")]
    [InlineData(true, false, null, "Output payload is required.")]
    public async Task OpenAsync_ValidatesRequiredOutputOnlyForSuccessfulResults(
        bool success, bool canceled, string? pluginError, string? expectedError)
    {
        var plugin = new RequiredOutputModal(new ModalOpenResult
        {
            Success = success,
            Canceled = canceled,
            Error = pluginError
        });
        var manager = new ModalExtensionManager([plugin]);
        var request = new ModalOpenRequest { ModalId = plugin.Modal.ModalId };

        var result = await manager.OpenAsync(request, TimeSpan.FromSeconds(10));

        Assert.False(result.Success);
        Assert.Equal(canceled, result.Canceled);
        Assert.Equal(expectedError, result.Error);
    }

    [Fact]
    public async Task OpenAsync_QueuedBlockingModalTimesOutWithoutInvokingPlugin()
    {
        var plugin = new BlockingModal();
        var manager = new ModalExtensionManager([plugin]);
        var request = new ModalOpenRequest { ModalId = plugin.Modal.ModalId };
        var testTimeout = TimeSpan.FromSeconds(5);
        using var runningCancellation = new CancellationTokenSource();

        var running = manager.OpenAsync(request, Timeout.InfiniteTimeSpan, runningCancellation.Token);
        try
        {
            await plugin.Entered.Task.WaitAsync(testTimeout);
            var queued = manager.OpenAsync(request, TimeSpan.FromMilliseconds(50));

            var result = await queued.WaitAsync(testTimeout);

            Assert.False(result.Success);
            Assert.True(result.Canceled);
            Assert.Equal($"Modal '{plugin.Modal.ModalId}' timed out.", result.Error);
            Assert.False(running.IsCompleted);
            Assert.Equal(1, plugin.InvocationCount);
        }
        finally
        {
            runningCancellation.Cancel();
            await running.WaitAsync(testTimeout);
        }
    }

    [Fact]
    public async Task OpenAsync_CancelingQueuedBlockingModal_ReturnsCanceledWithoutInvokingPlugin()
    {
        var plugin = new BlockingModal();
        var manager = new ModalExtensionManager([plugin]);
        var request = new ModalOpenRequest { ModalId = plugin.Modal.ModalId };
        var timeout = TimeSpan.FromSeconds(10);
        using var runningCancellation = new CancellationTokenSource();
        using var queuedCancellation = new CancellationTokenSource();

        var running = manager.OpenAsync(request, timeout, runningCancellation.Token);
        await plugin.Entered.Task.WaitAsync(timeout);

        var queued = manager.OpenAsync(request, timeout, queuedCancellation.Token);
        Assert.False(queued.IsCompleted);
        queuedCancellation.Cancel();
        var queuedResult = await queued.WaitAsync(timeout);

        runningCancellation.Cancel();
        var runningResult = await running.WaitAsync(timeout);

        Assert.False(queuedResult.Success);
        Assert.True(queuedResult.Canceled);
        Assert.True(runningResult.Canceled);
        Assert.Equal(runningResult.Error, queuedResult.Error);
        Assert.Equal(1, plugin.InvocationCount);
    }

    [Fact]
    public async Task OpenAsync_RunningModalTimesOutAndReleasesItsSlotBeforeLateSuccess()
    {
        var plugin = new LateSuccessModal();
        var manager = new ModalExtensionManager([plugin]);
        var request = new ModalOpenRequest { ModalId = plugin.Modal.ModalId };
        var testTimeout = TimeSpan.FromSeconds(5);
        var running = manager.OpenAsync(request, TimeSpan.FromMilliseconds(50));
        try
        {
            var result = await running.WaitAsync(testTimeout);

            Assert.True(plugin.FirstToken.IsCancellationRequested);
            Assert.False(plugin.LateResult.Task.IsCompleted);
            Assert.False(result.Success);
            Assert.True(result.Canceled);
            Assert.Equal($"Modal '{plugin.Modal.ModalId}' timed out.", result.Error);
            Assert.Null(result.Output);

            var nextResult = await manager.OpenAsync(request, testTimeout).WaitAsync(testTimeout);

            Assert.True(nextResult.Success, nextResult.Error);
            Assert.Equal("next", nextResult.Output?.Value);

            plugin.LateResult.SetResult(SuccessfulOutput("late"));
            Assert.Same(result, await running);
        }
        finally
        {
            plugin.LateResult.TrySetResult(SuccessfulOutput("late"));
        }
    }

    private static ModalOpenResult SuccessfulOutput(string value) =>
        new() { Success = true, Output = new ModalPayload("test.output", value) };

    private sealed class LateSuccessModal : IModalPluginCapability
    {
        private int invocationCount;

        public ModalDescriptor Modal { get; } =
            new("test.late-success", "Late success", 300, 200, [], null, new("test.output", true), true, false);

        public TaskCompletionSource<ModalOpenResult> LateResult { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public CancellationToken FirstToken { get; private set; }

        public Task<ModalOpenResult> OpenModalAsync(ModalOpenRequest request, CancellationToken cancellationToken)
        {
            if (Interlocked.Increment(ref invocationCount) == 1)
            {
                FirstToken = cancellationToken;
                return LateResult.Task;
            }

            return Task.FromResult(SuccessfulOutput("next"));
        }
    }

    private sealed class RequiredOutputModal(ModalOpenResult result) : IModalPluginCapability
    {
        public ModalDescriptor Modal { get; } =
            new("test.required-output", "Required output modal", 300, 200, [], null, new("test.output", true), true, true);

        public Task<ModalOpenResult> OpenModalAsync(ModalOpenRequest request, CancellationToken cancellationToken) =>
            Task.FromResult(result);
    }

    private sealed class BlockingModal : IModalPluginCapability
    {
        public ModalDescriptor Modal { get; } = new("test.blocking", "Blocking modal", 300, 200, [], null, null, true, true);

        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public int InvocationCount { get; private set; }

        public async Task<ModalOpenResult> OpenModalAsync(ModalOpenRequest request, CancellationToken cancellationToken)
        {
            InvocationCount++;
            Entered.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            return new ModalOpenResult { Success = true };
        }
    }
}
