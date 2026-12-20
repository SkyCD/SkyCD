using System;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Capabilities.Configuration;
using SkyCD.SDK.Capabilities.Sources;

namespace SkyCD.TestSupport;

public sealed class TestConfigurationPage(string title, Func<CancellationToken, Task<IPluginConfigurationPageInstance>> create,
    string? group = null, int order = 0, Func<CancellationToken, Task>? open = null) : IPluginConfigurationPage
{
    public string Title => title;
    public string? Group => group;
    public int Order => order;
    public Task<IPluginConfigurationPageInstance> CreatePageAsync(CancellationToken cancellationToken = default) => create(cancellationToken);
    public Task OpenAsync(CancellationToken cancellationToken = default) => open?.Invoke(cancellationToken) ?? Task.CompletedTask;
}

public sealed class TestConfigurationInstance(Func<object> createContent, Func<CancellationToken, Task<bool>> validate,
    Func<CancellationToken, Task>? commit = null, Action? dispose = null, Func<bool>? dirty = null) : IPluginConfigurationPageInstance
{
    private object? content;
    private bool committed;
    public object Content => content ??= createContent();
    public bool IsChanged => !committed && (dirty?.Invoke() ?? true);
    public Task<bool> ValidateAsync(CancellationToken cancellationToken = default) => validate(cancellationToken);
    public async Task CommitAsync(CancellationToken cancellationToken = default)
    {
        if (commit is not null) await commit(cancellationToken);
        committed = true;
    }
    public void Dispose() { dispose?.Invoke(); (content as IDisposable)?.Dispose(); }
}

public sealed class TestLiveSourceArea(Func<object> createContent, ILiveSourceConfigurationModel configuration,
    Func<CancellationToken, Task<bool>>? validate = null, Action? dispose = null) : ILiveSourceConfigurationArea
{
    private object? content;
    public object Content => content ??= createContent();
    public bool IsChanged => false;
    public ILiveSourceConfigurationModel Configuration => configuration;
    public Task<bool> ValidateAsync(CancellationToken cancellationToken = default) => validate?.Invoke(cancellationToken) ?? Task.FromResult(true);
    public void Dispose() { dispose?.Invoke(); (content as IDisposable)?.Dispose(); }
}
