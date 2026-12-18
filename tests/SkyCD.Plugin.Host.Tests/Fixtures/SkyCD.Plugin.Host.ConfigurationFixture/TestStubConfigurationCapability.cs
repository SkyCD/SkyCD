using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Capabilities.Configuration;
using SkyCD.SDK.Models;

namespace SkyCD.Plugin.Host.Tests.Samples;

public enum TestStubMode
{
    Success,
    Cancel,
    Throw,
    Delay,
    Deferred
}

public sealed class TestStubSettings : IModel
{
    public string? Greeting { get; set; }
}

public sealed class TestStubConfigurationCapability : IPluginConfigurationCapability<TestStubSettings>
{
    public static TestStubMode Mode { get; set; } = TestStubMode.Success;
    public static bool ThrowOnConfigurationRead { get; set; }
    public static Task<PluginConfigurationPage<TestStubSettings>>? DeferredPage { get; set; }

    public IReadOnlyList<PluginConfigurationDescriptor> Configurations => ThrowOnConfigurationRead
        ? throw new MissingMethodException(
            "Method not found: 'Void SkyCD.SDK.Capabilities.Configuration.PluginConfigurationDescriptor..ctor(System.String, System.String)'.")
        : [new PluginConfigurationDescriptor("tests.sample.config", "Test Stub Configuration")];

    public Task<PluginConfigurationPage<TestStubSettings>> CreatePageAsync(
        PluginConfigurationRequest<TestStubSettings> request,
        CancellationToken cancellationToken = default)
    {
        if (Mode == TestStubMode.Deferred) return DeferredPage!;
        if (Mode == TestStubMode.Throw) throw new InvalidOperationException("Test plugin failure during configuration");
        if (Mode == TestStubMode.Delay) return DelayedPageAsync(cancellationToken);
        return Task.FromResult(new PluginConfigurationPage<TestStubSettings>(
            () => new object(), token => AcceptAsync(token)));
    }

    private static async Task<PluginConfigurationPage<TestStubSettings>> DelayedPageAsync(CancellationToken token)
    {
        await Task.Delay(TimeSpan.FromSeconds(10), token);
        return new PluginConfigurationPage<TestStubSettings>(
            () => new object(),
            _ => Task.FromResult(new PluginConfigurationResult<TestStubSettings> { Success = true }));
    }

    private static async Task<PluginConfigurationResult<TestStubSettings>> AcceptAsync(
        CancellationToken cancellationToken = default)
    {
        switch (Mode)
        {
            case TestStubMode.Cancel:
                return new PluginConfigurationResult<TestStubSettings>
                {
                    Success = true,
                    Canceled = true,
                    Settings = new TestStubSettings { Greeting = "New Greeting" }
                };
            case TestStubMode.Throw:
                throw new InvalidOperationException("Test plugin failure during configuration");
            case TestStubMode.Delay:
                await Task.Delay(TimeSpan.FromSeconds(10), cancellationToken);
                return new PluginConfigurationResult<TestStubSettings> { Success = true };
            default:
                return new PluginConfigurationResult<TestStubSettings>
                {
                    Success = true,
                    Settings = new TestStubSettings { Greeting = "Test" }
                };
        }
    }
}
