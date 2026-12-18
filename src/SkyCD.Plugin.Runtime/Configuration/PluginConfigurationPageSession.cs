using System;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Plugin.Runtime.Storage;

namespace SkyCD.Plugin.Runtime.Configuration;

/// <summary>Host-owned handle around one typed plugin Options draft.</summary>
public sealed class PluginConfigurationPageSession : IDisposable
{
    private readonly object page;
    private bool disposed;

    internal PluginConfigurationPageSession(
        object page,
        Type settingsType,
        PluginSettingsSnapshot initialSettings)
    {
        this.page = page;
        SettingsType = settingsType;
        InitialSettings = initialSettings;
    }

    internal object Page => page;

    internal Type SettingsType { get; }

    public PluginSettingsSnapshot InitialSettings { get; }

    public object Content
    {
        get
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            return PluginConfigurationReflection.GetContent(page, SettingsType);
        }
    }

    public async Task<PluginConfigurationAcceptance> AcceptAsync(CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        var result = await PluginConfigurationReflection.AcceptPageAsync(page, SettingsType, cancellationToken)
            .ConfigureAwait(false);
        PluginSettingsSnapshot? accepted = null;
        if (result.Success)
        {
            var model = result.Settings ?? InitialSettings.ToObject();
            accepted = PluginSettingsSnapshot.FromModel(SettingsType, model);
        }

        return new PluginConfigurationAcceptance(result.Success, result.Canceled, accepted, result.Error);
    }

    public void Dispose()
    {
        if (disposed)
        {
            return;
        }

        disposed = true;
        PluginConfigurationReflection.DisposePage(page, SettingsType);
    }
}

/// <summary>Typed validation result from a plugin Options draft.</summary>
public sealed record PluginConfigurationAcceptance(
    bool Success,
    bool Canceled,
    PluginSettingsSnapshot? Settings,
    string? Error);
