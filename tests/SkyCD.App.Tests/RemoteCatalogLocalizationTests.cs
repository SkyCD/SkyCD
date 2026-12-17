using System.Globalization;
using SkyCD.App.InternetSources;
using SkyCD.SDK.Capabilities.Sources.RemoteCatalog;
using SkyCD.SDK.Capabilities.Sources.RemoteCatalog.Exceptions;
using SkyCD.Presentation.Localization;
using SkyCD.UI.Localization;
using Xunit;

namespace SkyCD.App.Tests;

public sealed class RemoteCatalogLocalizationTests
{
    [Fact]
    public void HostProviderFormatsSdkMessagesWithTranslations()
    {
        var previousProvider = RemoteCatalogMessages.Provider;
        var previousCulture = LocalizationService.Current.CurrentCulture;
        try
        {
            LocalizationService.Current.SetCulture(CultureInfo.GetCultureInfo("en"));
            RemoteCatalogMessages.Provider = new LocalizationRemoteCatalogMessageProvider();

            var exception = new RemoteConnectionException("ftp", "example.test");

            Assert.Equal(
                LocalizationService.Current.Format(TextKeys.FtpConnectionFailed, "example.test"),
                exception.Message);
            Assert.NotEqual(TextKeys.FtpConnectionFailed, exception.Message);
        }
        finally
        {
            LocalizationService.Current.SetCulture(previousCulture);
            RemoteCatalogMessages.Provider = previousProvider;
        }
    }
}
