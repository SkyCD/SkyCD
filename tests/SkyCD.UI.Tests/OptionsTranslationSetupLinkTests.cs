using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SkyCD.Plugin.Feature.Translation.Configuration;
using SkyCD.SDK.Capabilities.Configuration;
using SkyCD.UI.Localization;
using Xunit;

namespace SkyCD.UI.Tests;

public sealed class OptionsTranslationSetupLinkTests
{
    [AvaloniaTheory]
    [InlineData("google", "https://console.cloud.google.com/apis/credentials",
        "Open Google Cloud API credentials")]
    [InlineData("deepl-free", "https://www.deepl.com/en/your-account/keys", "Open DeepL API keys")]
    [InlineData("deepl-pro", "https://www.deepl.com/en/your-account/keys", "Open DeepL API keys")]
    [InlineData("azure", "https://portal.azure.com/#create/Microsoft.CognitiveServicesTextTranslation",
        "Open Azure Translator resource")]
    public async Task SelectedProviderShowsLocalizedCredentialLink(
        string backend, string expectedUrl, string expectedText)
    {
        var (window, link) = await ShowLinkAsync(backend);
        try
        {
            var text = Assert.IsType<TextBlock>(link.Content);
            Assert.True(link.IsEffectivelyVisible);
            Assert.Equal(expectedUrl, link.NavigateUri?.AbsoluteUri);
            Assert.Equal(expectedText, text.Text);
            Assert.Equal(expectedText, AutomationProperties.GetName(link));
            Assert.NotNull(text.TextDecorations);
            Assert.Contains(TextDecorationLocation.Underline,
                text.TextDecorations.Select(decoration => decoration.Location));
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaTheory]
    [InlineData("ai:provider/model")]
    [InlineData("google-web")]
    public async Task KeylessBackendHidesTheCredentialLink(string backend)
    {
        var (window, link) = await ShowLinkAsync(backend);
        try
        {
            Assert.False(link.IsEffectivelyVisible);
            Assert.Null(link.NavigateUri);
            Assert.Null(AutomationProperties.GetName(link));
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CredentialLinkKeepsReadableContrastInBothThemes(bool dark)
    {
        var (window, link) = await ShowLinkAsync("deepl-free", dark ? ThemeVariant.Dark : ThemeVariant.Light);
        try
        {
            var text = Assert.IsType<TextBlock>(link.Content);
            var foreground = Assert.IsAssignableFrom<ISolidColorBrush>(text.Foreground).Color;
            var background = Assert.IsAssignableFrom<ISolidColorBrush>(WindowBrush(link)).Color;

            var first = Luminance(foreground);
            var second = Luminance(background);
            var ratio = (Math.Max(first, second) + 0.05) / (Math.Min(first, second) + 0.05);
            Assert.True(ratio >= 4.5, $"The setup link has {ratio:F2}:1 contrast ({foreground} on {background}).");
        }
        finally
        {
            window.Close();
        }
    }

    private static async Task<(Window Window, HyperlinkButton Link)> ShowLinkAsync(
        string backend, ThemeVariant? theme = null)
    {
        var page = new TranslationsPage();
        LocalizationService.Current.Register("plugins.skycd.translation", page);
        using var configuration = await page.CreatePageAsync(new PluginConfigurationRequest
        {
            ConfigurationId = "translations",
            CurrentSettings = new Dictionary<string, string?> { ["backend"] = backend }
        });
        var window = new Window
        {
            Content = configuration.Content,
            Width = 640,
            Height = 480,
            RequestedThemeVariant = theme
        };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        var link = Assert.Single(window.GetVisualDescendants().OfType<HyperlinkButton>());
        return (window, link);
    }

    private static IBrush WindowBrush(Visual visual)
    {
        for (var current = visual.GetVisualParent(); current is not null; current = current.GetVisualParent())
        {
            var background = current switch
            {
                Border border => border.Background,
                Panel panel => panel.Background,
                Window window => window.Background,
                _ => null
            };
            if (background is ISolidColorBrush { Color.A: byte.MaxValue })
                return background;
        }

        return Brushes.White;
    }

    private static double Luminance(Color color)
    {
        static double Linearize(byte value)
        {
            var channel = value / 255d;
            return channel <= 0.04045 ? channel / 12.92 : Math.Pow((channel + 0.055) / 1.055, 2.4);
        }

        return 0.2126 * Linearize(color.R) + 0.7152 * Linearize(color.G) + 0.0722 * Linearize(color.B);
    }
}
