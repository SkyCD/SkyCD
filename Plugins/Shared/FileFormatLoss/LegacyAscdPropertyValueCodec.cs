using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;

namespace SkyCD.FileFormats;

internal static class LegacyAscdPropertyValueCodec
{
    private const string Encoding = "skycd-json-v1";
    internal const int MaximumDepth = 48;

    internal const string HistoricalJsonObjectAttribute = "skycdHistoricalJsonObject";

    internal static bool IsHistoricalPropertiesMarkup(string markup) => markup.TrimStart().StartsWith(
        $"<properties {HistoricalJsonObjectAttribute}=\"1\"", StringComparison.Ordinal);

    internal static string WriteHistoricalProperties(JsonElement properties, bool validateDesktopNames = false)
    {
        ValidateUniqueJsonKeys(properties);
        var root = new XElement("properties", new XAttribute(HistoricalJsonObjectAttribute, "1"));
        var saveNames = validateDesktopNames ? new HashSet<string>(StringComparer.OrdinalIgnoreCase) : null;
        var storageNames = validateDesktopNames ? new HashSet<string>(StringComparer.CurrentCultureIgnoreCase) : null;
        foreach (var member in properties.EnumerateObject())
        {
            if (saveNames?.Add(member.Name) == false || storageNames?.Add(member.Name) == false ||
                !CanPreserve(member.Name, member.Value) ||
                WriteProperty(member.Name, member.Value) is not { } property)
            {
                throw new UnsupportedHistoricalAscdPropertyException(member.Name);
            }

            root.Add(property);
        }

        return root.ToString(SaveOptions.DisableFormatting);
    }

    private static void ValidateUniqueJsonKeys(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Object)
        {
            var keys = new HashSet<string>(StringComparer.Ordinal);
            foreach (var member in value.EnumerateObject())
            {
                if (!keys.Add(member.Name))
                {
                    throw new DuplicateLegacyAscdPropertyException(member.Name);
                }

                ValidateUniqueJsonKeys(member.Value);
            }
        }
        else if (value.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in value.EnumerateArray())
            {
                ValidateUniqueJsonKeys(item);
            }
        }
    }

    internal static bool CanPreserve(string name, object? value) =>
        name.Length > 0 && IsXmlText(name) && CanEncode(value, 0);

    internal static string WriteProperties(IDictionary dictionary)
    {
        var root = new XElement("properties");
        foreach (DictionaryEntry entry in dictionary)
        {
            if (entry.Key?.ToString() is { } name && WriteProperty(name, entry.Value) is { } property)
            {
                root.Add(property);
            }
        }

        return root.ToString(SaveOptions.DisableFormatting);
    }

    private static XElement? WriteProperty(string name, object? value)
    {
        if (name.Length == 0 || !IsXmlText(name))
        {
            return null;
        }

        // Old readers ignore the encoding attribute and continue to read the value as text.
        if (CanEncode(value, 0))
        {
            if (value is JsonElement { ValueKind: JsonValueKind.String } element)
            {
                value = element.GetString();
            }

            if (value is string text && IsXmlText(text))
            {
                return CreateElement(name, text);
            }

            var property = CreateElement(name, JsonSerializer.Serialize(NormalizeJsonValue(value)));
            property.Add(new XAttribute("encoding", Encoding));
            return property;
        }

        var fallback = value is JsonElement { ValueKind: not JsonValueKind.Undefined } elementValue
            ? elementValue.GetRawText()
            : Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty;
        if (!IsXmlText(fallback))
        {
            fallback = JsonSerializer.Serialize(fallback);
        }

        return CreateElement(name, fallback);
    }

    internal static object? ReadProperty(XElement property, string value)
    {
        if (!string.Equals((string?)property.Attribute("encoding"), Encoding, StringComparison.Ordinal))
        {
            return value;
        }

        try
        {
            using var json = JsonDocument.Parse(value);
            return ReadJsonValue(json.RootElement);
        }
        catch (Exception exception) when (exception is JsonException or FormatException or OverflowException or InvalidOperationException)
        {
            // Recover the plain value from a malformed typed extension, as earlier readers do.
            return value;
        }
    }

    private static XElement CreateElement(string name, string value) =>
        new("property", new XAttribute("name", name), new XAttribute("value", value));

    private static bool CanEncode(object? value, int depth)
    {
        if (depth > MaximumDepth)
        {
            return false;
        }

        return value switch
        {
            null or bool or byte or sbyte or short or ushort or int or uint or long or ulong => true,
            string text => IsValidUnicode(text),
            float number => float.IsFinite(number),
            double number => double.IsFinite(number),
            JsonElement element => CanEncodeJson(element, depth),
            IDictionary dictionary => CanEncodeDictionary(dictionary, depth),
            Array array when !IsSupportedArray(array) => false,
            IList list => list.Cast<object?>().All(item => CanEncode(item, depth + 1)),
            _ => false
        };
    }

    private static bool CanEncodeDictionary(IDictionary dictionary, int depth)
    {
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (DictionaryEntry entry in dictionary)
        {
            if (entry.Key is not string key || !IsValidUnicode(key) || !keys.Add(key) ||
                !CanEncode(entry.Value, depth + 1))
            {
                return false;
            }
        }

        return true;
    }

    internal static bool IsSupportedArray(Array array) => array.Rank == 1 && array.GetLowerBound(0) == 0;

    private static bool CanEncodeJson(JsonElement value, int depth)
    {
        try
        {
            return value.ValueKind switch
            {
                JsonValueKind.Undefined => false,
                JsonValueKind.String => IsValidUnicode(value.GetString()!),
                JsonValueKind.Number => TryReadNumber(value, out _),
                JsonValueKind.Array => value.EnumerateArray().All(item => CanEncode(item, depth + 1)),
                JsonValueKind.Object => CanEncodeJsonObject(value, depth),
                _ => true
            };
        }
        catch (InvalidOperationException)
        {
            // System.Text.Json rejects an escaped unpaired UTF-16 surrogate when materializing text.
            return false;
        }
    }

    private static bool CanEncodeJsonObject(JsonElement value, int depth)
    {
        var keys = new HashSet<string>(StringComparer.Ordinal);
        return value.EnumerateObject().All(property => IsValidUnicode(property.Name) && keys.Add(property.Name) &&
            CanEncode(property.Value, depth + 1));
    }

    private static object? NormalizeJsonValue(object? value)
    {
        if (value is IDictionary dictionary)
        {
            var result = new Dictionary<string, object?>(StringComparer.Ordinal);
            foreach (DictionaryEntry entry in dictionary)
            {
                result.Add((string)entry.Key, NormalizeJsonValue(entry.Value));
            }

            return result;
        }

        return value switch
        {
            float number => (double)number,
            IList list => list.Cast<object?>().Select(NormalizeJsonValue).ToList(),
            _ => value
        };
    }

    private static object? ReadJsonValue(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Null => null,
        JsonValueKind.String => value.GetString(),
        JsonValueKind.True or JsonValueKind.False => value.GetBoolean(),
        JsonValueKind.Number => ReadNumber(value),
        JsonValueKind.Array => value.EnumerateArray().Select(ReadJsonValue).ToList(),
        JsonValueKind.Object => ReadObject(value),
        _ => throw new JsonException("Unsupported ASCD property value.")
    };

    private static Dictionary<string, object?> ReadObject(JsonElement value)
    {
        var result = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var property in value.EnumerateObject())
        {
            if (!result.TryAdd(property.Name, ReadJsonValue(property.Value)))
            {
                throw new JsonException("Duplicate ASCD property object key.");
            }
        }

        return result;
    }

    private static object ReadNumber(JsonElement value) =>
        TryReadNumber(value, out var number)
            ? number!
            : throw new JsonException("Unsupported ASCD property number.");

    private static bool TryReadNumber(JsonElement value, out object? number)
    {
        var raw = value.GetRawText();
        var canonical = CanonicalNumber(raw);
        if (raw.StartsWith('-') && canonical is { Digits: "0" })
        {
            number = -0.0d;
            return true;
        }

        if (value.TryGetInt64(out var signed))
        {
            number = signed;
            return true;
        }

        if (value.TryGetUInt64(out var unsigned))
        {
            number = unsigned;
            return true;
        }

        if (canonical is { } integer && integer.Exponent >= 0 &&
            integer.Exponent + integer.Digits.Length <= 20 &&
            ulong.TryParse(integer.Digits, NumberStyles.None, CultureInfo.InvariantCulture, out var magnitude))
        {
            var fits = true;
            for (var i = 0L; i < integer.Exponent; i++)
            {
                if (magnitude > ulong.MaxValue / 10)
                {
                    fits = false;
                    break;
                }

                magnitude *= 10;
            }

            if (fits && integer.Negative && magnitude <= (ulong)long.MaxValue + 1)
            {
                number = magnitude == (ulong)long.MaxValue + 1 ? long.MinValue : -(long)magnitude;
                return true;
            }

            if (fits && !integer.Negative)
            {
                number = magnitude <= long.MaxValue ? (object)(long)magnitude : magnitude;
                return true;
            }
        }

        // Couchbase supports binary floating-point but does not support Decimal. Verify that
        // converting to Double preserves the JSON amount, rather than silently rounding or underflowing.
        if (value.TryGetDouble(out var floating) && double.IsFinite(floating) &&
            canonical is { } original &&
            original == CanonicalNumber(floating.ToString("R", CultureInfo.InvariantCulture)))
        {
            number = floating;
            return true;
        }

        number = null;
        return false;
    }

    private static (bool Negative, string Digits, long Exponent)? CanonicalNumber(string text)
    {
        var exponentIndex = text.AsSpan().IndexOfAny('e', 'E');
        var mantissa = exponentIndex < 0 ? text : text[..exponentIndex];
        var negative = mantissa.StartsWith('-');
        if (negative)
        {
            mantissa = mantissa[1..];
        }

        var dot = mantissa.IndexOf('.');
        var fractionLength = dot < 0 ? 0 : mantissa.Length - dot - 1;
        var digits = mantissa.Replace(".", string.Empty, StringComparison.Ordinal).TrimStart('0');
        if (digits.Length == 0)
        {
            return (false, "0", 0);
        }

        var exponent = 0;
        if (exponentIndex >= 0 && !int.TryParse(text.AsSpan(exponentIndex + 1), NumberStyles.AllowLeadingSign,
                CultureInfo.InvariantCulture, out exponent))
        {
            return null;
        }

        var significantDigits = digits.TrimEnd('0');
        return (negative, significantDigits,
            (long)exponent - fractionLength + digits.Length - significantDigits.Length);
    }

    private static bool IsValidUnicode(string text)
    {
        for (var index = 0; index < text.Length; index++)
        {
            if (char.IsHighSurrogate(text[index]))
            {
                if (++index == text.Length || !char.IsLowSurrogate(text[index]))
                {
                    return false;
                }
            }
            else if (char.IsLowSurrogate(text[index]))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsXmlText(string value)
    {
        try
        {
            XmlConvert.VerifyXmlChars(value);
            return true;
        }
        catch (XmlException)
        {
            return false;
        }
    }
}
