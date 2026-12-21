using System;
using System.Globalization;
using Avalonia.Data.Converters;
using Avalonia.Controls;
using Avalonia.Media;
using SkyCD.SDK.Services.Exceptions;
using SkyCD.App.Icons;
using SkyCD.Presentation.ViewModels;

namespace SkyCD.App.Converters;

public sealed class MenuIconConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is byte[] bytes)
        {
            try { return IconArtworkResolver.Shared.ResolveImage(bytes) is IImage image ? new Image { Source = image } : null; }
            catch (PluginIconResolutionException) { return null; }
        }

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
