using System;
using System.Globalization;
using Avalonia.Data.Converters;
using IconPacks.Avalonia.Lucide;
using SkyCD.SDK.Capabilities.Sources;

namespace SkyCD.App.Converters;

public sealed class CaptureSourceIconConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value switch
        {
            SourceKind { UseDevicePicker: true } => PackIconLucideKind.Camera,
            SourceKind { UseFilePicker: true } => PackIconLucideKind.Film,
            _ => PackIconLucideKind.Globe
        };

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
