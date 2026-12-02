using System;
using System.Collections;
using System.Text.Json;

namespace SkyCD.Presentation.Catalog;

internal static class CatalogPropertyText
{
    internal static string Format(object? value, IFormatProvider? formatProvider = null)
    {
        if (value is IDictionary or IList)
        {
            try
            {
                return JsonSerializer.Serialize(value);
            }
            catch (Exception exception) when (exception is JsonException or NotSupportedException or ArgumentException)
            {
                // Keep the existing display for collection types that JSON cannot represent.
            }
        }

        return (formatProvider is null ? value?.ToString() : Convert.ToString(value, formatProvider)) ?? string.Empty;
    }
}
