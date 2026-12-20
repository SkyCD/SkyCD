using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace SkyCD.Plugin.Runtime.Storage;

/// <summary>
/// Maps typed plugin models to the JSON property names and storage values shared by settings and plugin
/// tables. Reads stay tolerant of values saved by older dictionary-based plugin settings.
/// </summary>
public static class PluginModelSerializer
{
    public static JsonSerializerOptions Options { get; } = CreateOptions();

    private static JsonSerializerOptions CreateOptions()
    {
        var options = new JsonSerializerOptions(JsonSerializerOptions.Web);
        options.Converters.Add(new JsonStringEnumConverter());
        options.NumberHandling = JsonNumberHandling.AllowReadingFromString;
        options.PropertyNameCaseInsensitive = true;
        return options;
    }

    public static JsonObject Serialize(object? model, Type modelType)
    {
        ArgumentNullException.ThrowIfNull(modelType);
        return JsonSerializer.SerializeToNode(model ?? Activator.CreateInstance(modelType), modelType, Options)
            as JsonObject ?? new JsonObject();
    }

    public static object Deserialize(Type modelType, JsonObject? source)
    {
        ArgumentNullException.ThrowIfNull(modelType);
        var normalized = Normalize(source, modelType) as JsonObject ?? new JsonObject();
        return JsonSerializer.Deserialize(normalized, modelType, Options)
               ?? Activator.CreateInstance(modelType)
               ?? throw new InvalidOperationException($"Plugin model '{modelType.FullName}' could not be created.");
    }

    public static TModel Deserialize<TModel>(JsonObject? source) where TModel : class =>
        (TModel)Deserialize(typeof(TModel), source);

    public static JsonObject ToJsonObject(IReadOnlyDictionary<string, object?>? source)
    {
        var result = new JsonObject();
        if (source is null)
        {
            return result;
        }

        foreach (var (key, value) in source)
        {
            result[key] = ToNode(value);
        }

        return result;
    }

    public static Dictionary<string, object?> ToNativeObject(JsonObject source)
    {
        ArgumentNullException.ThrowIfNull(source);
        var result = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in source)
        {
            result[key] = ToNativeValue(value);
        }

        return result;
    }

    public static object? ToNativeValue(JsonNode? node) => node switch
    {
        null => null,
        JsonObject value => ToNativeObject(value),
        JsonArray value => value.Select(ToNativeValue).ToList(),
        JsonValue value when value.TryGetValue<string>(out var text) => text,
        JsonValue value when value.TryGetValue<bool>(out var flag) => flag,
        JsonValue value when value.TryGetValue<int>(out var number) => number,
        JsonValue value when value.TryGetValue<long>(out var number) => number,
        JsonValue value when value.TryGetValue<double>(out var number) => number,
        JsonValue value when value.TryGetValue<decimal>(out var number) => number,
        _ => node.ToJsonString()
    };

    public static IReadOnlyDictionary<string, string?> ToLegacyStrings(JsonObject source)
    {
        ArgumentNullException.ThrowIfNull(source);
        var result = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in source)
        {
            result[key] = ToLegacyString(value);
        }

        return result;
    }

    public static string? ToLegacyString(JsonNode? node) => node switch
    {
        null => null,
        JsonValue value when value.TryGetValue<string>(out var text) => text,
        JsonValue value when value.TryGetValue<bool>(out var flag) => flag ? "True" : "False",
        JsonValue value when value.TryGetValue<int>(out var number) => number.ToString(CultureInfo.InvariantCulture),
        JsonValue value when value.TryGetValue<long>(out var number) => number.ToString(CultureInfo.InvariantCulture),
        JsonValue value when value.TryGetValue<double>(out var number) => number.ToString("R", CultureInfo.InvariantCulture),
        JsonValue value when value.TryGetValue<decimal>(out var number) => number.ToString(CultureInfo.InvariantCulture),
        _ => node.ToJsonString()
    };

    public static string? ReadString(JsonNode? node) => node switch
    {
        null => null,
        JsonValue value when value.TryGetValue<string>(out var text) => text,
        JsonValue value when value.TryGetValue<bool>(out var flag) => flag ? "True" : "False",
        JsonValue value when value.TryGetValue<int>(out var number) => number.ToString(CultureInfo.InvariantCulture),
        JsonValue value when value.TryGetValue<long>(out var number) => number.ToString(CultureInfo.InvariantCulture),
        JsonValue value when value.TryGetValue<double>(out var number) => number.ToString("R", CultureInfo.InvariantCulture),
        JsonValue value when value.TryGetValue<decimal>(out var number) => number.ToString(CultureInfo.InvariantCulture),
        _ => node.ToJsonString()
    };

    public static JsonNode? Normalize(JsonNode? node, Type targetType)
    {
        ArgumentNullException.ThrowIfNull(targetType);
        targetType = Nullable.GetUnderlyingType(targetType) ?? targetType;
        if (node is null)
        {
            return null;
        }

        if (targetType == typeof(object) || typeof(JsonNode).IsAssignableFrom(targetType))
        {
            return node.DeepClone();
        }

        if (targetType == typeof(string) || targetType == typeof(char) || targetType == typeof(Guid)
            || targetType == typeof(Uri) || targetType == typeof(TimeSpan)
            || targetType == typeof(DateTime) || targetType == typeof(DateTimeOffset))
        {
            return node.DeepClone();
        }

        if (targetType.IsEnum)
        {
            if (node is JsonValue enumValue && enumValue.TryGetValue<string>(out var enumText)
                && Enum.TryParse(targetType, enumText, ignoreCase: true, out var parsedEnum))
            {
                return JsonValue.Create(parsedEnum.ToString());
            }

            return node.DeepClone();
        }

        if (IsNumeric(targetType))
        {
            return NormalizeNumeric(node, targetType);
        }

        if (targetType == typeof(bool))
        {
            if (node is JsonValue boolValue && boolValue.TryGetValue<bool>(out _))
            {
                return node.DeepClone();
            }

            return ReadString(node) is { } text && bool.TryParse(text.Trim(), out var flag)
                ? JsonValue.Create(flag)
                : node.DeepClone();
        }

        var info = Options.GetTypeInfo(targetType);
        if (info.Kind == JsonTypeInfoKind.Enumerable)
        {
            var parsed = ParseJsonText(node);
            if (parsed is not JsonArray array)
            {
                return parsed?.DeepClone();
            }

            var elementType = info.ElementType ?? typeof(object);
            var result = new JsonArray();
            foreach (var item in array)
            {
                result.Add(Normalize(item, elementType));
            }

            return result;
        }

        if (info.Kind == JsonTypeInfoKind.Dictionary)
        {
            var parsed = ParseJsonText(node);
            if (parsed is not JsonObject dictionary)
            {
                return parsed?.DeepClone();
            }

            var valueType = info.ElementType?.GetGenericArguments().LastOrDefault() ?? typeof(object);
            var result = new JsonObject();
            foreach (var (key, value) in dictionary)
            {
                result[key] = Normalize(value, valueType);
            }

            return result;
        }

        if (info.Kind == JsonTypeInfoKind.Object)
        {
            var parsed = ParseJsonText(node);
            if (parsed is not JsonObject source)
            {
                return parsed?.DeepClone();
            }

            var result = new JsonObject();
            PropertyInfo? extensionProperty = null;
            var matchedKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var property in info.Properties)
            {
                if (property.AttributeProvider is PropertyInfo extensionInfo
                    && extensionInfo.GetCustomAttribute<JsonExtensionDataAttribute>() is not null)
                {
                    extensionProperty = extensionInfo;
                    continue;
                }

                var propertyName = property.AttributeProvider is PropertyInfo propertyInfo
                    ? propertyInfo.Name
                    : property.Name;
                var sourceKey = source.Select(pair => pair.Key).FirstOrDefault(key =>
                    string.Equals(key, propertyName, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(key, property.Name, StringComparison.OrdinalIgnoreCase));
                if (sourceKey is null
                    || !source.TryGetPropertyValue(sourceKey, out var propertyValue))
                {
                    continue;
                }

                matchedKeys.Add(sourceKey);
                result[property.Name] = Normalize(propertyValue, property.PropertyType);
            }

            if (extensionProperty is not null)
            {
                foreach (var (key, value) in source)
                {
                    if (!matchedKeys.Contains(key))
                    {
                        result[key] = value?.DeepClone();
                    }
                }
            }

            return result;
        }

        return node.DeepClone();
    }

    private static JsonNode? ParseJsonText(JsonNode node)
    {
        if (node is not JsonValue value || !value.TryGetValue<string>(out var text))
        {
            return node;
        }

        var trimmed = text.Trim();
        if (trimmed.Length == 0 || (trimmed[0] != '{' && trimmed[0] != '['))
        {
            return node;
        }

        try
        {
            return JsonNode.Parse(trimmed);
        }
        catch (JsonException)
        {
            return node;
        }
    }

    private static JsonNode NormalizeNumeric(JsonNode node, Type targetType)
    {
        if (node is JsonValue value)
        {
            if (!value.TryGetValue<string>(out var text))
            {
                return node.DeepClone();
            }

            object? converted = targetType == typeof(int) && int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var i) ? i
                : targetType == typeof(long) && long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var l) ? l
                : targetType == typeof(short) && short.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var s) ? s
                : targetType == typeof(byte) && byte.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var b) ? b
                : targetType == typeof(uint) && uint.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var ui) ? ui
                : targetType == typeof(ulong) && ulong.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var ul) ? ul
                : targetType == typeof(decimal) && decimal.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var m) ? m
                : targetType == typeof(double) && double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d
                : targetType == typeof(float) && float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var f) ? f
                : null;
            if (converted is not null)
            {
                return JsonSerializer.SerializeToNode(converted, targetType, Options)!;
            }
        }

        return node.DeepClone();
    }

    private static bool IsNumeric(Type type) =>
        type == typeof(int) || type == typeof(long) || type == typeof(short) || type == typeof(byte)
        || type == typeof(uint) || type == typeof(ulong) || type == typeof(ushort) || type == typeof(sbyte)
        || type == typeof(decimal) || type == typeof(double) || type == typeof(float);

    private static JsonNode? ToNode(object? value) => value switch
    {
        null => null,
        JsonNode node => node.DeepClone(),
        JsonElement element => ParseElement(element),
        string text => JsonValue.Create(text),
        bool flag => JsonValue.Create(flag),
        int number => JsonValue.Create(number),
        long number => JsonValue.Create(number),
        short number => JsonValue.Create(number),
        byte number => JsonValue.Create(number),
        uint number => JsonValue.Create(number),
        ulong number => JsonValue.Create(number),
        ushort number => JsonValue.Create(number),
        sbyte number => JsonValue.Create(number),
        double number => JsonValue.Create(number),
        float number => JsonValue.Create(number),
        decimal number => JsonValue.Create(number),
        DateTime date => JsonValue.Create(date),
        DateTimeOffset date => JsonValue.Create(date),
        Guid guid => JsonValue.Create(guid),
        Enum enumeration => JsonValue.Create(enumeration.ToString()),
        IDictionary<string, object?> dictionary => ToJsonObject(dictionary),
        IDictionary dictionary => ToJsonObject(dictionary),
        IEnumerable sequence when value is not string => ToJsonArray(sequence),
        _ => JsonSerializer.SerializeToNode(value, value.GetType(), Options)
    };

    private static JsonNode? ParseElement(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.Null or JsonValueKind.Undefined => null,
        JsonValueKind.String => JsonValue.Create(element.GetString()),
        JsonValueKind.True => JsonValue.Create(true),
        JsonValueKind.False => JsonValue.Create(false),
        JsonValueKind.Number when element.TryGetInt64(out var integer) => JsonValue.Create(integer),
        JsonValueKind.Number => JsonValue.Create(element.GetDouble()),
        JsonValueKind.Array => new JsonArray(element.EnumerateArray().Select(ParseElement).ToArray()),
        JsonValueKind.Object => ToJsonObject(element),
        _ => null
    };

    private static JsonObject ToJsonObject(JsonElement element)
    {
        var result = new JsonObject();
        foreach (var property in element.EnumerateObject())
        {
            result[property.Name] = ParseElement(property.Value);
        }

        return result;
    }

    private static JsonObject ToJsonObject(IDictionary<string, object?> dictionary)
    {
        var result = new JsonObject();
        foreach (var (key, value) in dictionary)
        {
            result[key] = ToNode(value);
        }

        return result;
    }

    private static JsonObject ToJsonObject(IDictionary dictionary)
    {
        var result = new JsonObject();
        foreach (DictionaryEntry entry in dictionary)
        {
            result[Convert.ToString(entry.Key, CultureInfo.InvariantCulture) ?? string.Empty] = ToNode(entry.Value);
        }

        return result;
    }

    private static JsonArray ToJsonArray(IEnumerable sequence)
    {
        var result = new JsonArray();
        foreach (var item in sequence)
        {
            result.Add(ToNode(item));
        }

        return result;
    }
}
