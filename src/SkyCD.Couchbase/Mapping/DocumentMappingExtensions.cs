using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using Couchbase.Lite;
using SkyCD.Couchbase.Decorators;

namespace SkyCD.Couchbase.Mapping;

public static class DocumentMappingExtensions
{
    public static MutableDocument ToMutableDocument<T>(this T source, string id)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(source);

        var document = new MutableDocument(id);
        new MutableDictionaryDecorator(document).WriteObject(source);
        return document;
    }

    public static T? FromDocument<T>(this Document? document)
        where T : class, new()
    {
        if (document is null)
        {
            return null;
        }

        return (T?)ReadObjectFromDictionary(document, typeof(T));
    }

    private static object? ReadObjectFromDictionary(IDictionaryObject dictionary, Type targetType)
    {
        var instance = Activator.CreateInstance(targetType);
        if (instance is null)
        {
            return null;
        }

        foreach (var property in targetType.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (!property.CanWrite || property.GetIndexParameters().Length > 0)
            {
                continue;
            }

            var raw = dictionary.GetValue(property.Name);
            if (raw is null)
            {
                continue;
            }

            var converted = ConvertToTargetType(raw, property.PropertyType);
            if (converted is not null)
            {
                property.SetValue(instance, converted);
            }
        }

        return instance;
    }

    private static object? ConvertToTargetType(object raw, Type targetType)
    {
        var nullableUnderlying = Nullable.GetUnderlyingType(targetType);
        var effectiveTarget = nullableUnderlying ?? targetType;

        // Containers inside an object-valued array still belong to the query's native context.
        // Materialize them before returning so callers can use them after that context is disposed.
        if (effectiveTarget == typeof(object))
        {
            return raw switch
            {
                IDictionaryObject dictionary => ReadNestedDictionary(dictionary),
                ArrayObject array => ConvertArray(array, typeof(List<object?>)),
                _ => raw
            };
        }

        if (effectiveTarget.IsInstanceOfType(raw))
        {
            return raw;
        }

        if (effectiveTarget.IsEnum)
        {
            if (raw is string enumString &&
                Enum.TryParse(effectiveTarget, enumString, ignoreCase: true, out var parsedEnum))
            {
                return parsedEnum;
            }

            var numericValue = Convert.ToInt64(raw, CultureInfo.InvariantCulture);
            return Enum.ToObject(effectiveTarget, numericValue);
        }

        if (effectiveTarget == typeof(string))
        {
            return Convert.ToString(raw, CultureInfo.InvariantCulture);
        }

        if (effectiveTarget == typeof(DateTimeOffset))
        {
            return raw switch
            {
                DateTimeOffset dateTimeOffset => dateTimeOffset,
                DateTime dateTime => new DateTimeOffset(dateTime),
                string stringValue when DateTimeOffset.TryParse(stringValue, CultureInfo.InvariantCulture,
                    DateTimeStyles.RoundtripKind, out var parsedOffset) => parsedOffset,
                string stringValue when DateTime.TryParse(stringValue, CultureInfo.InvariantCulture,
                    DateTimeStyles.RoundtripKind, out var parsedDateTime) => new DateTimeOffset(parsedDateTime),
                long unixMilliseconds => DateTimeOffset.FromUnixTimeMilliseconds(unixMilliseconds),
                double unixMillisecondsDouble => DateTimeOffset.FromUnixTimeMilliseconds(
                    Convert.ToInt64(unixMillisecondsDouble, CultureInfo.InvariantCulture)),
                _ => null
            };
        }

        if (effectiveTarget == typeof(DateTime))
        {
            return raw switch
            {
                DateTime dateTime => dateTime,
                DateTimeOffset dateTimeOffset => dateTimeOffset.UtcDateTime,
                string stringValue when DateTime.TryParse(stringValue, CultureInfo.InvariantCulture,
                    DateTimeStyles.RoundtripKind, out var parsedDateTime) => parsedDateTime,
                string stringValue when DateTimeOffset.TryParse(stringValue, CultureInfo.InvariantCulture,
                    DateTimeStyles.RoundtripKind, out var parsedOffset) => parsedOffset.UtcDateTime,
                _ => null
            };
        }

        if (effectiveTarget.IsPrimitive || effectiveTarget == typeof(decimal))
        {
            return Convert.ChangeType(raw, effectiveTarget, CultureInfo.InvariantCulture);
        }

        if (raw is IDictionaryObject dictionaryObject &&
            typeof(IDictionary<string, object?>).IsAssignableFrom(effectiveTarget))
        {
            var keys = dictionaryObject.Keys;
            var mapped = CreateDictionaryInstance(effectiveTarget, keys);
            foreach (var key in keys)
            {
                var value = dictionaryObject.GetValue(key);
                mapped[key] = value switch
                {
                    null => null,
                    _ => ConvertToTargetType(value, typeof(object))
                };
            }

            return mapped;
        }

        if (raw is ArrayObject dictionaryKeysArray &&
            typeof(IDictionary<string, object?>).IsAssignableFrom(effectiveTarget))
        {
            var keys = Enumerable.Range(0, dictionaryKeysArray.Count)
                .Select(dictionaryKeysArray.GetValue).OfType<string>().ToArray();
            var mapped = CreateDictionaryInstance(effectiveTarget, keys);
            foreach (var key in keys)
            {
                mapped.TryAdd(key, null);
            }

            return mapped;
        }

        // Backward compatibility: allow previously scalar string values
        // to hydrate into newer object documents with a writable Name property.
        if (raw is string legacyString)
        {
            var nameProperty = effectiveTarget.GetProperty("Name", BindingFlags.Public | BindingFlags.Instance);
            if (nameProperty is not null &&
                nameProperty.CanWrite &&
                nameProperty.PropertyType == typeof(string) &&
                nameProperty.GetIndexParameters().Length == 0)
            {
                var shaped = Activator.CreateInstance(effectiveTarget);
                if (shaped is not null)
                {
                    nameProperty.SetValue(shaped, legacyString);
                    return shaped;
                }
            }
        }

        return raw switch
        {
            IDictionaryObject rawDictionary => ReadObjectFromDictionary(rawDictionary, effectiveTarget),
            ArrayObject rawArray => ConvertArray(rawArray, effectiveTarget),
            _ => raw
        };
    }

    private static Dictionary<string, object?> ReadNestedDictionary(IDictionaryObject dictionary)
    {
        var result = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var key in dictionary.Keys)
        {
            var value = dictionary.GetValue(key);
            result.Add(key, value is null ? null : ConvertToTargetType(value, typeof(object)));
        }

        return result;
    }

    private static IDictionary<string, object?> CreateDictionaryInstance(
        Type dictionaryType, IEnumerable<string> storedKeys)
    {
        if (dictionaryType == typeof(Dictionary<string, object?>))
        {
            return new Dictionary<string, object?>(StringComparer.CurrentCultureIgnoreCase);
        }

        if (Activator.CreateInstance(dictionaryType) is IDictionary<string, object?> typedDictionary)
        {
            return typedDictionary is ICouchbaseDictionaryFactory factory
                ? factory.CreateForStoredKeys(storedKeys)
                : typedDictionary;
        }

        return new Dictionary<string, object?>(StringComparer.CurrentCultureIgnoreCase);
    }

    private static object ConvertArray(ArrayObject rawArray, Type targetType)
    {
        var elementType = targetType.IsArray
            ? targetType.GetElementType()!
            : targetType.GetGenericArguments().FirstOrDefault() ?? typeof(object);

        var values = new List<object?>(rawArray.Count);
        for (var i = 0; i < rawArray.Count; i++)
        {
            var value = rawArray.GetValue(i);
            values.Add(value is null ? null : ConvertToTargetType(value, elementType));
        }

        if (targetType.IsArray)
        {
            var array = Array.CreateInstance(elementType, values.Count);
            for (var i = 0; i < values.Count; i++)
            {
                array.SetValue(values[i], i);
            }

            return array;
        }

        var listType = typeof(List<>).MakeGenericType(elementType);
        var list = (IList)Activator.CreateInstance(listType)!;
        foreach (var value in values)
        {
            list.Add(value);
        }

        return list;
    }
}