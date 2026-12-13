using SkyCD.SDK.Capabilities.Sources.RemoteCatalog;
using SkyCD.Presentation.Localization;
using SkyCD.UI.Localization;

namespace SkyCD.App.InternetSources;

/// <summary>Routes SDK remote-catalog messages through the application translations.</summary>
internal sealed class LocalizationRemoteCatalogMessageProvider : IRemoteCatalogMessageProvider
{
    public string Get(string key) => LocalizationService.Current.Get(Map(key));

    public string Format(string key, params object?[] arguments) =>
        LocalizationService.Current.Format(Map(key), arguments!);

    /// <summary>
    /// The SDK still asks for the pre-nest <c>core.text.*</c> constants. The host catalog stores the same sentences under <c>core.message.shell.*</c>.
    /// </summary>
    private static string Map(string key) => key switch
    {
        RemoteCatalogMessageKeys.SchemeNotSupported => TextKeys.RemoteSchemeNotSupported,
        RemoteCatalogMessageKeys.AuthenticationFailed => TextKeys.RemoteAuthenticationFailed,
        RemoteCatalogMessageKeys.ConnectionFailed => TextKeys.RemoteConnectionFailed,
        RemoteCatalogMessageKeys.ListingNotSupported => TextKeys.RemoteListingNotSupported,
        RemoteCatalogMessageKeys.FtpAuthenticationFailed => TextKeys.FtpAuthenticationFailed,
        RemoteCatalogMessageKeys.FtpConnectionFailed => TextKeys.FtpConnectionFailed,
        RemoteCatalogMessageKeys.FtpListingNotSupported => TextKeys.FtpListingNotSupported,
        RemoteCatalogMessageKeys.DirectoryNotFound => TextKeys.RemoteDirectoryNotFound,
        RemoteCatalogMessageKeys.HostKeyUnknown => TextKeys.RemoteHostKeyUnknown,
        RemoteCatalogMessageKeys.HostKeyChanged => TextKeys.RemoteHostKeyChanged,
        RemoteCatalogMessageKeys.CertificateValidationFailed => TextKeys.RemoteCertificateValidationFailed,
        RemoteCatalogMessageKeys.TlsHandshakeFailed => TextKeys.RemoteTlsHandshakeFailed,
        RemoteCatalogMessageKeys.TlsUpgradeRejected => TextKeys.RemoteTlsUpgradeRejected,
        RemoteCatalogMessageKeys.TlsDataProtectionRejected => TextKeys.RemoteTlsDataProtectionRejected,
        RemoteCatalogMessageKeys.SmbConnectionFailed => TextKeys.SmbConnectionFailed,
        RemoteCatalogMessageKeys.SmbAuthenticationFailed => TextKeys.SmbAuthenticationFailed,
        RemoteCatalogMessageKeys.SmbListingNotSupported => TextKeys.SmbListingNotSupported,
        RemoteCatalogMessageKeys.PortNotSupported => TextKeys.RemotePortNotSupported,
        RemoteCatalogMessageKeys.PlatformNotSupported => TextKeys.RemotePlatformNotSupported,
        RemoteCatalogMessageKeys.WebDavConnectionFailed => TextKeys.WebDavConnectionFailed,
        RemoteCatalogMessageKeys.WebDavAuthenticationFailed => TextKeys.WebDavAuthenticationFailed,
        RemoteCatalogMessageKeys.WebDavListingNotSupported => TextKeys.WebDavListingNotSupported,
        _ => key,
    };
}
