using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Microsoft.Extensions.Localization;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.ViewModels;

public sealed class PropertyValueLocalizer : IStringLocalizer
{
    private readonly CultureInfo? fixedCulture;

    public PropertyValueLocalizer(CultureInfo? fixedCulture = null)
    {
        this.fixedCulture = fixedCulture;
    }

    public LocalizedString this[string name] => new(name, Resolve(name));

    public LocalizedString this[string name, params object[] arguments] =>
        new(name, string.Format(fixedCulture ?? LocalizationService.Current.CurrentCulture, Resolve(name), arguments));

    public IEnumerable<LocalizedString> GetAllStrings(bool includeParentCultures)
    {
        yield return this["Unknown"];
        yield return this["Yes"];
        yield return this["No"];
        yield return this["AllSupportedFiles"];
        yield return this["AllFiles"];
    }

    public IStringLocalizer WithCulture(CultureInfo culture)
    {
        return new PropertyValueLocalizer(culture);
    }

    /// <summary>
    /// Callers still pass the pre-nest names (<c>Yes</c>, <c>NotScanned</c>, <c>AttributeArchive</c>).
    /// The catalog stores them under <c>core.column.values.*</c> in snake_case.
    /// </summary>
    private string Resolve(string key)
    {
        var catalogKey = "core.column.values." + ToSnake(key);
        var value = LocalizationService.Current.Get(catalogKey, fixedCulture ?? CultureInfo.CurrentUICulture);
        return string.Equals(value, catalogKey, StringComparison.Ordinal) ? key : value;
    }

    private static string ToSnake(string value)
    {
        var builder = new StringBuilder(value.Length + 4);
        for (var index = 0; index < value.Length; index++)
        {
            var character = value[index];
            if (char.IsUpper(character) && builder.Length > 0)
            {
                var previous = value[index - 1];
                var nextIsLower = index + 1 < value.Length && char.IsLower(value[index + 1]);
                if (char.IsLower(previous) || char.IsDigit(previous) || (char.IsUpper(previous) && nextIsLower))
                {
                    builder.Append('_');
                }
            }

            builder.Append(char.ToLowerInvariant(character));
        }

        return builder.ToString();
    }
}
