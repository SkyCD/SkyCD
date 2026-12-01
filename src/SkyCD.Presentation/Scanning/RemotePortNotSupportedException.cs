using System;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.Scanning;

public sealed class RemotePortNotSupportedException(string scheme, int requestedPort, int defaultPort)
    : NotSupportedException(LocalizationService.Current.Format(
        TextKeys.RemotePortNotSupported, scheme.ToUpperInvariant(), requestedPort, defaultPort))
{
}
