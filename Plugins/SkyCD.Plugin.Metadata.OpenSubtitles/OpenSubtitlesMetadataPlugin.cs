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
    private readonly Func<string?> readKey;
    private readonly Func<string?, string?, CancellationToken, Task<OpenSubtitlesVideoLookup.VideoMatch?>> lookup;
    private IHostDialogApi? dialogApi;

    public OpenSubtitlesMetadataPlugin()
    {
        readKey = settings.ReadKey;
        lookup = OpenSubtitlesVideoLookup.FindAsync;
    }

    internal OpenSubtitlesMetadataPlugin(Func<string?> readKey,
        Func<string?, string?, CancellationToken, Task<OpenSubtitlesVideoLookup.VideoMatch?>> lookup)
    {
        this.readKey = readKey;
        this.lookup = lookup;
    }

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
        cancellationToken.ThrowIfCancellationRequested();
        if (request.File is not { ContentType: { } contentType } file ||
            !contentType.StartsWith("video/", StringComparison.OrdinalIgnoreCase))
        {
            return OnlineMetadataResult.Failure(Id, null, "A video source is required.");
        }

        var key = readKey();
        if (string.IsNullOrWhiteSpace(key))
        {
            return OnlineMetadataResult.Failure(Id, null, "OpenSubtitles API key is missing.");
        }

        var hash = await OpenSubtitlesHash.ComputeAsync(file.Source, cancellationToken).ConfigureAwait(false);
        if (hash is null)
        {
            return OnlineMetadataResult.Failure(Id, null, "The video source is unavailable or too small.");
        }

        var match = await lookup(hash, key, cancellationToken)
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
