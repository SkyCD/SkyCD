using System;
using System.Collections.Generic;
using System.Globalization;
using Microsoft.Extensions.Localization;
using SkyCD.Presentation.Localization;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.ViewModels;

public sealed class PropertyValueLocalizer : IStringLocalizer
{
    private readonly CultureInfo? fixedCulture;

    public PropertyValueLocalizer(CultureInfo? fixedCulture = null)
    {
        this.fixedCulture = fixedCulture;
    }

    public LocalizedString this[string name]
    {
        get
        {
            var value = Resolve(name);
            return new(name, value, string.Equals(value, name, StringComparison.Ordinal));
        }
    }

    public LocalizedString this[string name, params object[] arguments]
    {
        get
        {
            var value = Resolve(name);
            var formatted = string.Format(fixedCulture ?? LocalizationService.Current.CurrentCulture, value, arguments);
            return new(name, formatted, string.Equals(value, name, StringComparison.Ordinal));
        }
    }

    public IEnumerable<LocalizedString> GetAllStrings(bool includeParentCultures)
    {
        yield return this[ColumnValueKeys.Unknown];
        yield return this[ColumnValueKeys.Yes];
        yield return this[ColumnValueKeys.No];
        yield return this[ColumnValueKeys.AllSupportedFiles];
        yield return this[ColumnValueKeys.AllFiles];
    }

    public IStringLocalizer WithCulture(CultureInfo culture)
    {
        return new PropertyValueLocalizer(culture);
    }

    private string Resolve(string key) =>
        LocalizationService.Current.Get(key, fixedCulture ?? CultureInfo.CurrentUICulture);
}
