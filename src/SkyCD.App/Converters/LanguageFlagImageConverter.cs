using System;
using System.Globalization;
using Avalonia.Data.Converters;
using SkyCD.App.Icons;

namespace SkyCD.App.Converters;

/// <summary>
/// Paints the language flags of the UI as colored Twemoji artwork, the same solid-fill pipeline the toolbar
/// icons use (issue #1022). The emoji names a country rather than an entry of a fixed list, so a language
/// pack a user adds paints its own flag (issue #2607).
/// </summary>
public sealed class LanguageFlagImageConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => TwemojiFlagArtwork.Paint(value as string);

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
