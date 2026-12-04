using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Plugin.Metadata.OpenSubtitles.Configuration;
using SkyCD.Plugin.Metadata.OpenSubtitles.Sources;
using SkyCD.Plugin.Metadata.OpenSubtitles.Views;
using SkyCD.SDK.Capabilities.Configuration;
using SkyCD.SDK.Capabilities.Media;
using SkyCD.SDK.Capabilities.Ui;
using SkyCD.SDK.Localization;

namespace SkyCD.Plugin.Metadata.OpenSubtitles;

public sealed class OpenSubtitlesMetadataPlugin : IOnlineMetadataSourceCapability, IPluginConfigurationCapability,
    IHostDialogConsumer, ILocalizationPluginCapability
{
    private const string Id = "opensubtitles";
    private readonly OpenSubtitlesSettings settings = new();
    private IHostDialogApi? dialogApi;

    public string SourceId => Id;
    public string DisplayName => "OpenSubtitles";
    public IReadOnlyList<string> KnownHosts => ["opensubtitles.com"];
    public IReadOnlyList<PluginConfigurationDescriptor> Configurations => [new(Id, DisplayName)];

    public void InitializeDialogApi(IHostDialogApi api) => dialogApi = api;

    public IReadOnlyDictionary<string, string> GetTranslations() => OpenSubtitlesSettingsText.Catalogs;

    public Task<PluginConfigurationPage> CreatePageAsync(PluginConfigurationRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        if (!string.Equals(request.ConfigurationId, Id, StringComparison.Ordinal))
        {
            throw new ArgumentException("Unknown OpenSubtitles configuration page.", nameof(request));
        }

        OpenSubtitlesSettingsView? view = null;
        return Task.FromResult(new PluginConfigurationPage(
            () => view = new OpenSubtitlesSettingsView(settings, dialogApi),
            token =>
            {
                token.ThrowIfCancellationRequested();
                view?.PrepareSettings();
                return Task.FromResult(new PluginConfigurationResult
                {
                    Success = true,
                    Settings = request.CurrentSettings
                });
            }));
    }

    public async Task<OnlineMetadataResult> FetchAsync(OnlineMetadataRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var key = settings.ReadKey();
        if (string.IsNullOrWhiteSpace(key))
        {
            return OnlineMetadataResult.Failure(Id, null, "OpenSubtitles API key is missing.");
        }

        var match = await OpenSubtitlesVideoLookup.FindAsync(request.Query, key, cancellationToken)
            .ConfigureAwait(false);
        if (match is null)
        {
            return OnlineMetadataResult.Failure(Id, null, "No unambiguous OpenSubtitles release match.");
        }

        var identity = new Dictionary<string, string>
        {
            ["ImdbId"] = match.ImdbId.ToString(CultureInfo.InvariantCulture),
            ["Title"] = match.Title
        };
        if (match.SeriesImdbId is { } seriesId)
        {
            identity["SeriesImdbId"] = seriesId.ToString(CultureInfo.InvariantCulture);
        }
        return OnlineMetadataResult.Success(Id, null, identity);
    }
}
