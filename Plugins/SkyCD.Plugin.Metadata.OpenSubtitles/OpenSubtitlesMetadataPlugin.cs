using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using SkyCD.Plugin.Metadata.OpenSubtitles.Configuration;
using SkyCD.Plugin.Metadata.OpenSubtitles.Sources;
using SkyCD.Plugin.Metadata.OpenSubtitles.Views;
using SkyCD.SDK.Capabilities.Configuration;
using SkyCD.SDK.Capabilities.Media;
using SkyCD.SDK.Localization;
using SkyCD.UI.Localization;

namespace SkyCD.Plugin.Metadata.OpenSubtitles;

public sealed class OpenSubtitlesMetadataPlugin : IOnlineMetadataSourceCapability, IPluginConfigurationCapability,
    ILocalizationPluginCapability
{
    private const string Id = "opensubtitles";
    private readonly OpenSubtitlesSettings settings = new();

    public string SourceId => Id;
    public string DisplayName => "OpenSubtitles";
    public IReadOnlyList<string> KnownHosts => ["opensubtitles.com"];
    public IReadOnlyList<PluginConfigurationDescriptor> Configurations => [new(Id, DisplayName)];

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

        TextBox? input = null;
        return Task.FromResult(new PluginConfigurationPage(
            () =>
            {
                input = new TextBox { Text = settings.ReadKey(), PasswordChar = '●' };
                return new OpenSubtitlesSettingsView(input);
            },
            token =>
            {
                token.ThrowIfCancellationRequested();
                try
                {
                    if (input is not null) settings.WriteKey(input.Text?.Trim() ?? string.Empty);
                    return Task.FromResult(new PluginConfigurationResult
                    {
                        Success = true,
                        Settings = request.CurrentSettings
                    });
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    return Task.FromResult(new PluginConfigurationResult
                    {
                        Success = false,
                        Error = LocalizationService.Current.Get(OpenSubtitlesSettingsText.SaveFailed)
                    });
                }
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
