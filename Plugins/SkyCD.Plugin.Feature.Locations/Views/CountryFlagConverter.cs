using System;
using System.Globalization;
using Avalonia.Data.Converters;
using Flags.Icons;

namespace SkyCD.Plugin.Feature.Locations.Views;

/// <summary>
/// Maps an ISO 3166-1 alpha-2 country code to the matching FlagHub artwork of the country picker.
/// Codes without artwork resolve to <see cref="FlagHubFlag.None"/>, which paints nothing so the row
/// keeps its name and alignment.
/// </summary>
public sealed class CountryFlagConverter : IValueConverter
{
    public static FlagHubFlag Resolve(string? countryCode)
    {
        if (countryCode is not { Length: 2 } code ||
            !char.IsAsciiLetter(code[0]) || !char.IsAsciiLetter(code[1]))
        {
            return FlagHubFlag.None;
        }

        return Enum.TryParse<FlagHubFlag>(code, ignoreCase: true, out var flag) ? flag : FlagHubFlag.None;
    }

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        Resolve(value as string);

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
