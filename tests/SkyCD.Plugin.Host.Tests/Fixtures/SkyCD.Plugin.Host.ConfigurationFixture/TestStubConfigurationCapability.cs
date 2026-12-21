using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.UI.Configuration;
using SkyCD.SDK.Database.Collections;

namespace SkyCD.Plugin.Host.Tests.Samples;

public enum TestStubMode
{
    Success,
    Cancel,
    Throw,
    Delay,
    Deferred
}

public sealed class TestStubSettings : IModel<string>
{
    public string Id => "settings";
    public string? Greeting { get; set; }
}

public sealed class TestStubConfigurationCapability : IPluginConfigurationCapability, IPluginConfigurationPage
{
    public static TestStubMode Mode { get; set; } = TestStubMode.Success;
    public static bool ThrowOnConfigurationRead { get; set; }
    public static Task<IPluginConfigurationPageInstance>? DeferredPage { get; set; }
    public string Title => "Test Stub Configuration";
    public IReadOnlyDictionary<string, IPluginConfigurationPage> ConfigurationPages => ThrowOnConfigurationRead
        ? throw new MissingMethodException("The configuration contract is unavailable.")
        : new Dictionary<string, IPluginConfigurationPage> { ["tests.sample.config"] = this };

    public Task OpenAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

    public async Task<IPluginConfigurationPageInstance> CreatePageAsync(CancellationToken cancellationToken = default)
    {
        if (Mode == TestStubMode.Deferred) return await DeferredPage!;
        if (Mode == TestStubMode.Throw) throw new InvalidOperationException("Test plugin failure during configuration");
        if (Mode == TestStubMode.Delay) await Task.Delay(TimeSpan.FromSeconds(10), cancellationToken);
        return new StubInstance();
    }

    private sealed class StubInstance : IPluginConfigurationPageInstance
    {
        public object Content { get; } = new();
        public bool IsChanged => true;
        public async Task<bool> ValidateAsync(CancellationToken cancellationToken = default)
        {
            if (Mode == TestStubMode.Throw) throw new InvalidOperationException("Test plugin failure during configuration");
            if (Mode == TestStubMode.Delay) await Task.Delay(TimeSpan.FromSeconds(10), cancellationToken);
            return Mode != TestStubMode.Cancel;
        }
        public Task CommitAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    }
}
