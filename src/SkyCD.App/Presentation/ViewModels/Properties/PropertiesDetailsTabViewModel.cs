using System;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using SkyCD.Plugin.Runtime.Configuration;
using SkyCD.SDK.UI.Catalog.PropertiesTabs;
using SkyCD.Presentation.ViewModels.PropertiesTabs;

namespace SkyCD.Presentation.ViewModels;

/// <summary>
/// Host view model for one plugin-contributed per-entry tab inside the Properties dialog. The host creates
/// the tab once and disposes it with the dialog; the plugin-owned content is created on first access.
/// </summary>
public sealed class PropertiesDetailsTabViewModel(ICatalogItemPropertiesTab contribution, ICatalogItemPropertiesTabInstance tab) : ObservableObject, IDisposable
{
    private readonly PluginConfigurationPageSession session = new(tab);
    private readonly string title = contribution.Title;

    /// <summary>Gets the stable contribution key used to select the tab.</summary>
    public string Key { get; } = contribution.Key;

    /// <summary>Gets the localized tab header.</summary>
    public string Title => contribution is ICorePropertiesTab core ? core.Title : title;

    public bool IsVisible => contribution is not ICorePropertiesTab core || core.IsVisible;

    internal bool IsCore => contribution is ICorePropertiesTab;

    internal void RefreshMetadata()
    {
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(IsVisible));
    }

    /// <summary>Gets the embeddable control rendered inside the tab.</summary>
    public object Content => session.Content;

    public bool IsChanged => session.IsChanged;

    public Task<bool> ValidateAsync() => session.ValidateAsync(CancellationToken.None);

    public Task CommitAsync() => session.CommitAsync(CancellationToken.None);

    /// <summary>Releases the plugin-owned tab content.</summary>
    public void Dispose() => session.Dispose();
}
