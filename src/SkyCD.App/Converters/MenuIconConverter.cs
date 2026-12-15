using System;
using System.Globalization;
using Avalonia.Data.Converters;
using SkyCD.App.Icons;
using SkyCD.Presentation.ViewModels;

namespace SkyCD.App.Converters;

public sealed class MenuIconConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not StatusMenuIcon statusIcon)
        {
            return value;
        }

        return StatusIconResolver.CreateControl(statusIcon.IconGlyph,
            StatusIconResolver.ResolveBrush(statusIcon.IconColor), size: 14);
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
