using System;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Capabilities.Configuration;

namespace SkyCD.Plugin.Runtime.Configuration;

/// <summary>Host-owned handle for an editable plugin Options page instance.</summary>
public sealed class PluginConfigurationPageSession(IPluginConfigurationPageInstance page) : IDisposable
{
    private bool disposed;
    public object Content { get { ObjectDisposedException.ThrowIf(disposed, this); return page.Content; } }
    public bool IsChanged => !disposed && page.IsChanged;
    public Task<bool> ValidateAsync(CancellationToken cancellationToken) => page.ValidateAsync(cancellationToken);
    public Task CommitAsync(CancellationToken cancellationToken) => page.CommitAsync(cancellationToken);
    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        page.Dispose();
    }
}
