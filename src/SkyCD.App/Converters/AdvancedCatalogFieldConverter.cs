using SkyCD.Presentation.Localization;
using System;
using System.Globalization;
using Avalonia.Data.Converters;
using SkyCD.Presentation.Search;
using SkyCD.Presentation.ViewModels;
using SkyCD.UI.Localization;

namespace SkyCD.App.Converters;

public sealed class AdvancedCatalogFieldConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value switch
    {
        AdvancedCatalogField.Name or AdvancedFindSortKey.Name => LocalizationService.Current.Get(TextKeys.Name2),
        AdvancedCatalogField.FullPath or AdvancedFindSortKey.FullPath => LocalizationService.Current.Get(TextKeys.AdvancedFieldFullPath),
        AdvancedCatalogField.Extension => LocalizationService.Current.Get(TextKeys.AdvancedFieldExtension),
        AdvancedCatalogField.DocumentType => LocalizationService.Current.Get(TextKeys.AdvancedFieldDocumentType),
        AdvancedCatalogField.SizeBytes => LocalizationService.Current.Get(TextKeys.AdvancedFieldSizeBytes),
        AdvancedFindSortKey.Size => LocalizationService.Current.Get(TextKeys.Size),
        AdvancedFindSortKey.Type => LocalizationService.Current.Get(AppUiKeys.Type),
        AdvancedCatalogField.Status or AdvancedFindSortKey.Status => LocalizationService.Current.Get(AppUiKeys.Status),
        AdvancedCatalogField.CustomProperty => LocalizationService.Current.Get(TextKeys.AdvancedFieldCustomProperty),
        AdvancedCatalogField.Metadata => LocalizationService.Current.Get(TextKeys.AdvancedFieldMetadata),
        AdvancedCatalogField.Location => LocalizationService.Current.Get(AppUiKeys.Location),
        AdvancedCatalogField.QuickFind => LocalizationService.Current.Get(AppUiKeys.QuickFind),
        AdvancedCatalogField.Contributed => LocalizationService.Current.Get(TextKeys.AdvancedFilterPluginField),
        _ => value?.ToString()
    };

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
