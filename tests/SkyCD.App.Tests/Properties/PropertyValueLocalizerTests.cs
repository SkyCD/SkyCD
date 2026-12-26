using System;
using System.Globalization;
using SkyCD.Presentation.Localization;
using SkyCD.Presentation.ViewModels;
using SkyCD.UI.Localization;
using Xunit;

namespace SkyCD.App.Tests;

public sealed class PropertyValueLocalizerTests : IDisposable
{
    private readonly CultureInfo originalCulture = LocalizationService.Current.CurrentCulture;

    public void Dispose()
    {
        LocalizationService.Current.SetCulture(originalCulture);
    }

    [Theory]
    [InlineData(ColumnValueKeys.Unknown, "Nežinoma")]
    [InlineData(ColumnValueKeys.Yes, "Taip")]
    [InlineData(ColumnValueKeys.No, "Ne")]
    [InlineData(ColumnValueKeys.NotScanned, "Nenuskaityta")]
    [InlineData(ColumnValueKeys.AllSupportedFiles, "Visi palaikomi failai")]
    [InlineData(ColumnValueKeys.AllFiles, "Visi failai")]
    public void CanonicalKeys_ResolveCatalogValues(string key, string expected)
    {
        LocalizationService.Current.SetCulture(CultureInfo.GetCultureInfo("lt"));
        var localizer = new PropertyValueLocalizer();

        var localized = localizer[key];

        Assert.Equal(expected, localized.Value);
        Assert.False(localized.ResourceNotFound);
    }

    [Theory]
    [InlineData("Yes")]
    [InlineData("NotScanned")]
    [InlineData("AttributeArchive")]
    public void PreNestNames_AreNotConverted(string name)
    {
        LocalizationService.Current.SetCulture(CultureInfo.GetCultureInfo("lt"));
        var localizer = new PropertyValueLocalizer();

        var localized = localizer[name];

        Assert.Equal(name, localized.Value);
        Assert.True(localized.ResourceNotFound);
    }
}
