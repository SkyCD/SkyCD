using System;
using System.Globalization;
using Avalonia.Data.Converters;

namespace SkyCD.Plugin.Feature.Locations.Views;

/// <summary>Maps an ISO 3166-1 alpha-2 country code to its flag, or null when no flag is available.</summary>
public sealed class CountryFlagConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        CountryFlags.GetImage(value as string);

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
