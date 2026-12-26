using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;

namespace SkyCD.Core.Catalog.FileFormats;

internal static class NativeJsonPropertyValue
{
    internal static bool TryRead(JsonElement element, out object? value)
    {
        try
        {
            return TryReadValue(element, out value);
        }
        catch (InvalidOperationException)
        {
            // Escaped unpaired surrogates cannot become valid .NET strings.
            value = null;
            return false;
        }
    }

    private static bool TryReadValue(JsonElement element, out object? value)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Null:
                value = null;
                return true;
            case JsonValueKind.String:
                value = element.GetString();
                return true;
            case JsonValueKind.True:
            case JsonValueKind.False:
                value = element.GetBoolean();
                return true;
            case JsonValueKind.Number:
                return TryReadNumber(element, out value);
            case JsonValueKind.Array:
                var items = new List<object?>(element.GetArrayLength());
                foreach (var item in element.EnumerateArray())
                {
                    if (!TryReadValue(item, out var parsed))
                    {
                        value = null;
                        return false;
                    }

                    items.Add(parsed);
                }

                value = items;
                return true;
            case JsonValueKind.Object:
                var properties = new Dictionary<string, object?>(StringComparer.Ordinal);
                foreach (var property in element.EnumerateObject())
                {
                    if (!TryReadValue(property.Value, out var parsed) || !properties.TryAdd(property.Name, parsed))
                    {
                        value = null;
                        return false;
                    }
                }

                value = properties;
                return true;
            default:
                value = null;
                return false;
        }
    }

    private static bool TryReadNumber(JsonElement element, out object? value)
    {
        // Preserve the sign even when the JSON token would otherwise parse as an integer.
        if (element.GetRawText().StartsWith('-') && element.TryGetDouble(out var zero) &&
            zero == 0d && IsSameNumber(element, "0"))
        {
            value = -0d;
            return true;
        }

        if (element.TryGetInt64(out var signed))
        {
            value = signed;
            return true;
        }

        if (element.TryGetUInt64(out var unsigned))
        {
            value = unsigned;
            return true;
        }

        // Int64 and UInt64 parsing accepts only integer tokens, even if a decimal point or
        // exponent describes an exact integer. Decimal gives us an exact candidate to check.
        if (element.TryGetDecimal(out var integer) && decimal.Truncate(integer) == integer &&
            integer is >= long.MinValue and <= ulong.MaxValue &&
            IsSameNumber(element, integer.ToString("0", CultureInfo.InvariantCulture)))
        {
            value = integer <= long.MaxValue ? (object)(long)integer : (ulong)integer;
            return true;
        }

        // Check the Double's round-trip text to reject rounding and underflow.
        if (element.TryGetDouble(out var number) && double.IsFinite(number) &&
            IsSameNumber(element, number.ToString("R", CultureInfo.InvariantCulture)))
        {
            value = number;
            return true;
        }

        value = null;
        return false;
    }

    private static bool IsSameNumber(JsonElement element, string text)
    {
        using var roundTrip = JsonDocument.Parse(text);
        return JsonElement.DeepEquals(element, roundTrip.RootElement);
    }
}
