using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using SkyCD.Plugin.Metadata.MusicBrainz;
using SkyCD.Plugin.Metadata.MusicBrainz.Configuration;
using SkyCD.Plugin.Metadata.OpenLibrary;
using SkyCD.Plugin.Metadata.OpenLibrary.Configuration;
using SkyCD.SDK.Capabilities.Configuration;
using SkyCD.SDK.Localization;
using SkyCD.UI.Localization;
using Xunit;

namespace SkyCD.UI.Tests;

public sealed class LookupOptionsTests
{
    [AvaloniaFact]
    [Trait("HostPlugin", "SkyCD.Plugin.Metadata.MusicBrainz")]
    public async Task MusicBrainzPageExplainsMediaMetadataNetworkAndDependency()
    {
        var capability = new MusicBrainzMetadataPlugin();

        await AssertPageAsync(capability, "plugins.skycd.metadata-musicbrainz", MusicBrainzSettingsText.Catalogs);
    }

    [AvaloniaFact]
    [Trait("HostPlugin", "SkyCD.Plugin.Metadata.OpenLibrary")]
    public async Task OpenLibraryPageExplainsMediaMetadataNetworkAndDependency()
    {
        var capability = new OpenLibraryMetadataPlugin();

        await AssertPageAsync(capability, "plugins.skycd.metadata-openlibrary", OpenLibrarySettingsText.Catalogs);
    }

    private static async Task AssertPageAsync(IPluginConfigurationCapability capability, string localizationNamespace,
        IReadOnlyDictionary<string, string> catalogs)
    {
        LocalizationService.Current.Register(localizationNamespace, new CatalogProvider(catalogs));
        var descriptor = Assert.Single(capability.Configurations);
        using var page = await capability.CreatePageAsync(new PluginConfigurationRequest
        {
            ConfigurationId = descriptor.ConfigurationId
        });
        var window = new Window { Content = page.Content, Width = 560, Height = 420 };
        window.Show();
        window.UpdateLayout();
        try
        {
            AssertPageTexts(window, localizationNamespace, catalogs);
        }
        finally
        {
            window.Close();
        }
    }

    private static void AssertPageTexts(Window window, string localizationNamespace,
        IReadOnlyDictionary<string, string> catalogs)
    {
        var localization = LocalizationService.Current;
        var keys = catalogs["en"].Split('\n')
            .Where(static line => line.StartsWith("ui.", System.StringComparison.Ordinal))
            .Select(static line => line[..line.IndexOf(':')].Trim())
            .ToArray();
        Assert.Equal(5, keys.Length);
        foreach (var key in keys)
        {
            var text = Assert.Single(window.GetVisualDescendants().OfType<TextBlock>(),
                candidate => candidate.Text == localization.Get(localizationNamespace + "." + key));
            Assert.True(text.IsEffectivelyVisible);
            Assert.True(text.TextWrapping == Avalonia.Media.TextWrapping.Wrap);
        }
    }

    private sealed class CatalogProvider(IReadOnlyDictionary<string, string> catalogs) : ITranslationProvider
    {
        public IReadOnlyDictionary<string, string> GetTranslations() => catalogs;
    }
}
