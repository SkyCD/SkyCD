using System;
using System.Globalization;

namespace SkyCD.Plugin.Feature.Locations.Exceptions;

/// <summary>Raised when an embedded Locations localization catalog cannot be served.</summary>
internal sealed class LocationsLocalizationException : Exception
{
    private const string MissingMessage = "The embedded Locations localization catalog '{0}' could not be served.";

    private LocationsLocalizationException(string message) : base(message)
    {
    }

    internal static LocationsLocalizationException ForMissingCatalog(string cultureName) =>
        new(string.Format(CultureInfo.InvariantCulture, MissingMessage, cultureName));
}
