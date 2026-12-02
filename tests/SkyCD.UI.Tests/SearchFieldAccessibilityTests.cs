using System.Globalization;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using SkyCD.App.Views;
using SkyCD.UI.Localization;
using Xunit;

namespace SkyCD.UI.Tests;

public sealed class SearchFieldAccessibilityTests
{
    [AvaloniaTheory]
    [InlineData("en", "Media, folder, or file path", "Search Options categories", "Search tools")]
    [InlineData("lt", "Laikmenos, aplanko arba failo kelias", "Ieškoti parinkčių kategorijų", "Ieškoti įrankių")]
    public void SearchFieldsExposeLocalizedAutomationNames(
        string culture, string catalogName, string categoriesName, string toolsName)
    {
        var localization = LocalizationService.Current;
        var originalCulture = localization.CurrentCulture;
        try
        {
            localization.SetCulture(CultureInfo.GetCultureInfo(culture));
            var find = new CatalogFindWindow();
            var options = new OptionsWindow();

            AssertAutomationName(find, "QueryTextBox", catalogName);
            AssertAutomationName(options, "SettingsSearchBox", categoriesName);
            AssertAutomationName(options, "McpToolSearchBox", toolsName);
        }
        finally
        {
            localization.SetCulture(originalCulture);
        }
    }

    private static void AssertAutomationName(Window window, string name, string expected)
    {
        var field = window.FindControl<TextBox>(name);
        Assert.NotNull(field);
        var peer = ControlAutomationPeer.CreatePeerForElement(field);
        Assert.Equal(expected, peer.GetName());
    }
}
