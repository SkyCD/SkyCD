using SkyCD.Presentation.Localization;
using System;
using System.Globalization;
using Avalonia.Data.Converters;
using SkyCD.Presentation.Search;
using SkyCD.UI.Localization;

namespace SkyCD.App.Converters;

public sealed class AdvancedCatalogComparisonConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value switch
    {
        DuplicateFilterMode.None => LocalizationService.Current.Get(AppUiKeys.AdvancedFindAllFiles),
        DuplicateFilterMode.Duplicates => LocalizationService.Current.Get(AppUiKeys.AdvancedFindDuplicates),
        DuplicateFilterMode.Uniques => LocalizationService.Current.Get(AppUiKeys.AdvancedFindUniques),
        ComparisonAlgorithm.Sha256 => "SHA-256",
        ComparisonAlgorithm.Crc32 => "CRC32",
        _ => null
    };

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
