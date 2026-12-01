using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Data.Converters;
using SkyCD.Presentation.ViewModels;
using SkyCD.UI.Localization;

namespace SkyCD.App.Converters;

public sealed class InternetSourceGroupsConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not IEnumerable<IGrouping<string, AddToListInternetSource>> groups)
        {
            return null;
        }

        var items = new List<object>();
        foreach (var group in groups)
        {
            var heading = new TextBlock { Text = LocalizationService.Current.Get(group.Key), Classes = { "caption" } };
            items.Add(new ComboBoxItem { Content = heading, IsEnabled = false, Focusable = false });
            items.AddRange(group);
        }

        return items;
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
