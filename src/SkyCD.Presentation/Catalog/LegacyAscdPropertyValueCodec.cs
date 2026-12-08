using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Xml.Linq;

namespace SkyCD.Presentation.Catalog;

internal static class LegacyAscdPropertyValueCodec
{
    private const string Encoding = "skycd-json-v1";
    internal const int MaximumDepth = 48;

    internal const string HistoricalJsonObjectAttribute = "skycdHistoricalJsonObject";

    internal static bool IsHistoricalPropertiesMarkup(string markup) => markup.TrimStart().StartsWith(
        $"<properties {HistoricalJsonObjectAttribute}=\"1\"", StringComparison.Ordinal);

    internal static bool IsJsonPropertyName(string name) => name.Length > 0 && IsValidUnicode(name);

    internal static bool CanPreserveJson(string name, object? value) =>
        IsJsonPropertyName(name) && CanEncode(value, 0);

    internal static bool IsOriginalPropertiesMarkup(string xml)
    {
        var trimmed = xml.TrimStart();
        return trimmed.StartsWith("<ArrayOfScdPropertyItem", StringComparison.Ordinal) ||
            trimmed.StartsWith("<?xml", StringComparison.Ordinal) &&
            trimmed.Contains("<ArrayOfScdPropertyItem", StringComparison.Ordinal);
    }

    internal static Dictionary<string, object?> ReadOriginalProperties(XElement root)
    {
        var result = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var item in root.Elements("scdPropertyItem"))
        {
            if ((string?)item.Element("Key") is { Length: > 0 } key)
            {
                result[key] = ReadOriginalValue(item.Element("Value"));
            }
        }

        return result;
    }

    private static object? ReadOriginalValue(XElement? element)
    {
        XNamespace schemaInstance = "http://www.w3.org/2001/XMLSchema-instance";
        if (element is null || (string?)element.Attribute(schemaInstance + "nil") is "true" or "1")
        {
            return null;
        }

        var text = element.Value;
        var type = (string?)element.Attribute(schemaInstance + "type");
        var separator = type?.IndexOf(':') ?? -1;
        if (separator < 0 ||
            element.GetNamespaceOfPrefix(type![..separator])?.NamespaceName != "http://www.w3.org/2001/XMLSchema")
        {
            return text;
        }

        return type[(separator + 1)..] switch
        {
            "boolean" when text.Trim() is "true" or "1" => true,
            "boolean" when text.Trim() is "false" or "0" => false,
            "byte" or "short" or "int" or "long" or "integer" or "unsignedByte" or "unsignedShort" or
                "unsignedInt" or "unsignedLong" when long.TryParse(text, NumberStyles.Integer,
                    CultureInfo.InvariantCulture, out var signed) => signed,
            "unsignedLong" when ulong.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture,
                out var unsigned) => unsigned,
            "float" or "double" when double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture,
                out var floating) && double.IsFinite(floating) => floating,
            _ => text
        };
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
            if (entry.Key is not string key || !IsJsonPropertyName(key) || !keys.Add(key) ||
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
        return value.EnumerateObject().All(property => IsJsonPropertyName(property.Name) && keys.Add(property.Name) &&
            CanEncode(property.Value, depth + 1));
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
}
