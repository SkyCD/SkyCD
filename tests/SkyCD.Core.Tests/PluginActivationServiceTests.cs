using NuGet.Versioning;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Core.BackgroundServices;
using SkyCD.Plugin.Runtime.Discovery;
using SkyCD.SDK.Plugins;
using Xunit;

namespace SkyCD.Core.Tests;

/// <summary>
/// The Options apply path re-discovers plugins. These tests verify that their standalone
/// background tasks start once per discovery pass and stop when the plugin is disabled.
/// </summary>
public sealed class PluginActivationServiceTests
{
    [Fact]
    public async Task RepeatedDiscoveryPassesKeepTheSameTaskRunning()
    {
        var task = new CountingTask();
        var service = new PluginActivationService(new AppBackgroundServiceHost([]));
        try
        {
            await service.ApplyAsync(Plugins(task));
            await task.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await service.ApplyAsync(Plugins(task));
            await service.ApplyAsync(Plugins(task));
            Assert.Equal(1, task.Starts);
            Assert.Equal(0, task.Stops);
            Assert.Equal(1, service.ActiveCount);
        }
        finally
        {
            await service.DeactivateAllAsync();
        }
        Assert.Equal(1, task.Stops);
    }

    [Fact]
    public async Task ReplacedInstanceStopsTheOldTaskBeforeStartingTheNewOne()
    {
        var first = new CountingTask();
        var second = new CountingTask();
        var service = new PluginActivationService(new AppBackgroundServiceHost([]));
        try
        {
            await service.ApplyAsync(Plugins(first));
            await first.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await service.ApplyAsync(Plugins(second));
            await second.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(1, first.Stops);
            Assert.Equal(1, second.Starts);
            Assert.Equal(1, service.ActiveCount);
        }
        finally
        {
            await service.DeactivateAllAsync();
        }
    }

    [Fact]
    public async Task DisabledAndReenabledPluginStopsAndRestartsItsTask()
    {
        var task = new CountingTask();
        var service = new PluginActivationService(new AppBackgroundServiceHost([]));
        try
        {
            await service.ApplyAsync(Plugins(task));
            await task.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await service.ApplyAsync([]);
            await service.ApplyAsync([]);
            Assert.Equal(1, task.Stops);
            Assert.Equal(0, service.ActiveCount);
            task.Started = new(TaskCreationOptions.RunContinuationsAsynchronously);
            await service.ApplyAsync(Plugins(task));
            await task.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(2, task.Starts);
            Assert.Equal(1, service.ActiveCount);
        }
        finally
        {
            await service.DeactivateAllAsync();
        }
    }

    [Fact]
    public async Task InvalidScheduleDoesNotKeepTheTaskActive()
    {
        var task = new CountingTask { RescheduleInterval = -1 };
        var service = new PluginActivationService(new AppBackgroundServiceHost([]));
        await service.ApplyAsync(Plugins(task));
        Assert.Equal(0, service.ActiveCount);
        task.RescheduleInterval = 0;
        try
        {
            await service.ApplyAsync(Plugins(task));
            await task.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(1, service.ActiveCount);
        }
        finally
        {
            await service.DeactivateAllAsync();
        }
    }

    [Fact]
    public async Task CanceledStopRetainsTaskUntilRetry()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var stopping = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var task = new TestTask(0, async token =>
        {
            started.SetResult();
            try
            {
                await Task.Delay(Timeout.Infinite, token);
            }
            finally
            {
                stopping.SetResult();
                await release.Task;
            }
        });
        var service = new PluginActivationService(new AppBackgroundServiceHost([]));
        using var cancellation = new CancellationTokenSource();
        await service.ApplyAsync(Plugins(task));
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var stop = service.DeactivateAllAsync(cancellation.Token);
        try
        {
            await stopping.Task.WaitAsync(TimeSpan.FromSeconds(5));
            cancellation.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => stop);
            Assert.Equal(1, service.ActiveCount);
        }
        finally
        {
            release.TrySetResult();
            await service.DeactivateAllAsync();
        }
        Assert.Equal(0, service.ActiveCount);
    }

    [Fact]
    public async Task ScheduledTaskRetriesAfterAFaultAndSharedShutdownCancelsTheNextRun()
    {
        var runningAgain = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var stopped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var attempts = 0;
        var task = new TestTask(1, async cancellationToken =>
        {
            if (Interlocked.Increment(ref attempts) == 1)
            {
                throw new InvalidOperationException("Test failure.");
            }

            runningAgain.SetResult();
            try
            {
                await Task.Delay(Timeout.Infinite, cancellationToken);
            }
            finally
            {
                stopped.SetResult();
            }
        });
        var host = new AppBackgroundServiceHost([]);
        var service = new PluginActivationService(host);
        var plugin = new DiscoveredPlugin
        {
            Id = "scheduler.test",
            Name = "Scheduler test",
            Version = new Version(1, 0),
            MinHostVersion = new NuGetVersion(1, 0, 0),
            FileName = "SchedulerTest.dll",
            Capabilities = [],
            BackgroundTasks = [task]
        };

        try
        {
            await service.ApplyAsync([plugin]);
            await runningAgain.Task.WaitAsync(TimeSpan.FromSeconds(5));
        }
        finally
        {
            await host.StopAsync(CancellationToken.None);
        }

        Assert.True(stopped.Task.IsCompletedSuccessfully);
        Assert.Equal(2, attempts);
        Assert.Equal(0, service.ActiveCount);
    }

    private sealed class TestTask(int interval, Func<CancellationToken, Task> run) : IBackgroundTask
    {
        public int RescheduleInterval => interval;

        public Task RunAsync(CancellationToken cancellationToken) => run(cancellationToken);
    }

    private static IReadOnlyCollection<DiscoveredPlugin> Plugins(params IBackgroundTask[] tasks) =>
    [
        new DiscoveredPlugin
        {
            Id = "scheduler.test",
            Name = "Scheduler test",
            Version = new Version(1, 0, 0),
            MinHostVersion = new NuGetVersion(1, 0, 0),
            FileName = "SchedulerTest.dll",
            Capabilities = [],
            BackgroundTasks = tasks
        }
    ];

    private sealed class CountingTask : IBackgroundTask
    {
        public int Starts;
        public int Stops;
        public int RescheduleInterval { get; set; }
        public TaskCompletionSource Started { get; set; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task RunAsync(CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref Starts);
            Started.TrySetResult();
            try
            {
                await Task.Delay(Timeout.Infinite, cancellationToken);
            }
            finally
            {
                Interlocked.Increment(ref Stops);
            }
        }
    }
}
