using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using SkyCD.Documents.Collections;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.SDK.Capabilities.Sources;
using KnownPropertyKeys = SkyCD.SDK.Properties.KnownPropertyKeys;

namespace SkyCD.Documents;

/// <summary>
/// Resolves catalog property models from built-in registrations and active plugin providers.
/// </summary>
public static class CatalogPropertyModelRegistry
{
    private const string ProtectedPrefix = "skycd:protected:v1:";

    private static readonly KeyValuePair<string, Type>[] BuiltInModels =
    [
        new(KnownPropertyKeys.LiveSourceConfiguration, typeof(ILiveSourceConfigurationModel)),
        new(KnownPropertyKeys.ItemLocation, typeof(ItemLocation))
    ];

    private static volatile Snapshot snapshot = CreateSnapshot(BuiltInModels, Array.Empty<KeyValuePair<string, Type>>());

    public static IReadOnlyDictionary<string, Type> Registrations => snapshot.Models;

    public static bool IsRegisteredProperty(string propertyName) =>
        !string.IsNullOrWhiteSpace(propertyName) && snapshot.ByName.ContainsKey(propertyName);

    public static void SetPluginModels(IEnumerable<KeyValuePair<string, Type>>? pluginModels)
    {
        var models = pluginModels?.ToArray() ?? Array.Empty<KeyValuePair<string, Type>>();
        snapshot = CreateSnapshot(BuiltInModels, models);
    }

    public static bool IsRegisteredModelValue(object? value)
    {
        if (value is null)
        {
            return false;
        }

        var current = snapshot;
        var valueType = value.GetType();
        if (current.ByType.ContainsKey(valueType))
        {
            return true;
        }

        return current.Models.Values.Any(modelType => modelType.IsAssignableFrom(valueType));
    }

    public static bool TrySerializeModelValue(object? value, out object? serialized) =>
        TrySerializeModel(propertyName: null, value, hasStoredBaseline: false, storedBaseline: null, out serialized);

    public static bool TrySerializeModel(
        string? propertyName,
        object? value,
        bool hasStoredBaseline,
        object? storedBaseline,
        out object? serialized)
    {
        serialized = value;
        if (value is null || !TryResolveRegistration(propertyName, value, out var registration))
        {
            return false;
        }

        try
        {
            var element = JsonSerializer.SerializeToElement(value, value.GetType(), JsonSerializerOptions.Web);
            var graph = NormalizeJsonElement(element);
            if (hasStoredBaseline && graph is Dictionary<string, object?> output &&
                TryNormalizeBaseline(storedBaseline, out var normalizedBaseline) &&
                normalizedBaseline is Dictionary<string, object?> baseline)
            {
                var declaredNames = registration.GetDeclaredNames(value.GetType());
                foreach (var (key, preserved) in baseline)
                {
                    if (!declaredNames.Contains(key))
                    {
                        output[key] = preserved;
                    }
                }
            }

            serialized = graph;
            return true;
        }
        catch (Exception)
        {
            if (hasStoredBaseline && TryNormalizeBaseline(storedBaseline, out var fallback))
            {
                serialized = fallback;
                return true;
            }

            serialized = value;
            return false;
        }
    }

    public static bool TryConvertProperty(string propertyName, object? stored, out object? value)
    {
        value = stored;
        var result = Hydrate(propertyName, stored);
        if (result.Outcome != HydrationOutcome.Hydrated)
        {
            return false;
        }

        value = result.Value;
        return true;
    }

    public static PropertiesCollection SerializeCollectionForStorage(PropertiesCollection source)
    {
        List<(string Key, object? Value)>? updates = null;
        foreach (var pair in source)
        {
            var hasBaseline = source.TryGetOriginalStoredValue(pair.Key, out var baseline);
            if (TrySerializeModel(pair.Key, pair.Value, hasBaseline, baseline, out var serialized) &&
                !ReferenceEquals(pair.Value, serialized))
            {
                updates ??= [];
                updates.Add((pair.Key, serialized));
            }
        }

        if (updates is null)
        {
            return source;
        }

        var copy = new PropertiesCollection(source);
        foreach (var (key, value) in updates)
        {
            copy.SetStorageValue(key, value);
        }

        return copy;
    }

    internal static bool TryGetRegistration(string propertyName, out Registration registration) =>
        snapshot.ByName.TryGetValue(propertyName, out registration!);

    internal static HydrationResult Hydrate(string propertyName, object? stored)
    {
        if (!TryGetRegistration(propertyName, out var registration) ||
            stored is null ||
            registration.ModelType.IsInstanceOfType(stored) ||
            registration.ModelType.IsInterface)
        {
            return HydrationResult.Skipped;
        }

        object? normalized;
        try
        {
            normalized = NormalizeValue(stored);
        }
        catch (Exception)
        {
            return HydrationResult.Malformed;
        }

        if (normalized is null || ContainsEncryptedValue(normalized))
        {
            return HydrationResult.Skipped;
        }

        if (TryHydrateModel(registration, normalized, out var model))
        {
            return new HydrationResult(HydrationOutcome.Hydrated, model, HasBaseline: true, Baseline: normalized);
        }

        return HydrationResult.Malformed;
    }

    internal static object? NormalizeValue(object? value)
    {
        switch (value)
        {
            case null:
                return null;
            case JsonElement element:
                return NormalizeJsonElement(element);
            case byte[] bytes:
                return bytes;
            case string text:
                return text;
            case bool boolean:
                return boolean;
            case sbyte or byte or short or ushort or int or uint or long or ulong or float or double or decimal:
                return value;
            case IDictionary<string, object?> dictionary:
                {
                    var result = new Dictionary<string, object?>(StringComparer.Ordinal);
                    foreach (var pair in dictionary)
                    {
                        result[pair.Key] = NormalizeValue(pair.Value);
                    }

                    return result;
                }
            case IReadOnlyDictionary<string, object?> readOnlyDictionary:
                {
                    var result = new Dictionary<string, object?>(StringComparer.Ordinal);
                    foreach (var pair in readOnlyDictionary)
                    {
                        result[pair.Key] = NormalizeValue(pair.Value);
                    }

                    return result;
                }
            case IDictionary dictionary:
                {
                    var result = new Dictionary<string, object?>(StringComparer.Ordinal);
                    foreach (DictionaryEntry entry in dictionary)
                    {
                        if (entry.Key is not null)
                        {
                            result[entry.Key.ToString() ?? string.Empty] = NormalizeValue(entry.Value);
                        }
                    }

                    return result;
                }
            case IEnumerable enumerable:
                {
                    var result = new List<object?>();
                    foreach (var item in enumerable)
                    {
                        result.Add(NormalizeValue(item));
                    }

                    return result;
                }
            default:
                return value;
        }
    }

    internal static bool IsEncryptedStoredValue(object? value) =>
        value is string text && text.StartsWith(ProtectedPrefix, StringComparison.Ordinal);

    private static Snapshot CreateSnapshot(
        IReadOnlyList<KeyValuePair<string, Type>> builtInModels,
        IReadOnlyList<KeyValuePair<string, Type>> pluginModels)
    {
        var byName = new Dictionary<string, Registration>(StringComparer.OrdinalIgnoreCase);
        var byType = new Dictionary<Type, Registration>();
        var models = new Dictionary<string, Type>(StringComparer.OrdinalIgnoreCase);

        foreach (var model in builtInModels.Concat(pluginModels))
        {
            if (TryCreateRegistration(model.Key, model.Value, out var registration) &&
                byName.TryAdd(registration.PropertyName, registration))
            {
                models.Add(registration.PropertyName, registration.ModelType);
                byType.TryAdd(registration.ModelType, registration);
            }
        }

        return new Snapshot(byName, byType, new ReadOnlyDictionary<string, Type>(models));
    }

    private static bool TryCreateRegistration(string? propertyName, Type? modelType, out Registration registration)
    {
        registration = null!;
        if (string.IsNullOrWhiteSpace(propertyName) ||
            modelType is null ||
            !IsValidModelType(modelType))
        {
            return false;
        }

        try
        {
            var declaredNames = modelType.IsInterface
                ? new HashSet<string>(StringComparer.OrdinalIgnoreCase)
                : new HashSet<string>(
                    JsonSerializerOptions.Web.GetTypeInfo(modelType).Properties.Select(property => property.Name),
                    StringComparer.OrdinalIgnoreCase);
            registration = new Registration(propertyName, modelType, declaredNames);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static bool IsValidModelType(Type modelType)
    {
        if (modelType == typeof(object) ||
            modelType == typeof(void) ||
            modelType.IsGenericTypeDefinition ||
            modelType.IsPointer ||
            modelType.IsByRef ||
            modelType.ContainsGenericParameters)
        {
            return false;
        }

        if (modelType.IsInterface)
        {
            return true;
        }

        if (modelType.IsAbstract)
        {
            return false;
        }

        if (modelType.IsValueType)
        {
            return true;
        }

        return modelType.GetConstructor(
            BindingFlags.Public | BindingFlags.Instance,
            binder: null,
            Type.EmptyTypes,
            modifiers: null) is not null;
    }

    private static bool TryResolveRegistration(string? propertyName, object value, out Registration registration)
    {
        var current = snapshot;
        if (!string.IsNullOrWhiteSpace(propertyName) &&
            current.ByName.TryGetValue(propertyName, out var named) &&
            named.ModelType.IsInstanceOfType(value))
        {
            registration = named;
            return true;
        }

        var valueType = value.GetType();
        if (current.ByType.TryGetValue(valueType, out var exact))
        {
            registration = exact;
            return true;
        }

        foreach (var candidate in current.Models)
        {
            if (candidate.Value.IsAssignableFrom(valueType))
            {
                if (current.ByName.TryGetValue(candidate.Key, out var found))
                {
                    registration = found;
                    return true;
                }
            }
        }

        registration = null!;
        return false;
    }

    private static bool TryHydrateModel(Registration registration, object? normalized, out object? model)
    {
        model = null;
        var hook = registration.TryParseMethod;
        if (hook is not null)
        {
            try
            {
                var arguments = new object?[] { normalized, null };
                var parsed = hook.Invoke(null, arguments) is true;
                if (parsed &&
                    arguments[1] is not null &&
                    registration.ModelType.IsInstanceOfType(arguments[1]))
                {
                    model = arguments[1];
                    return true;
                }
            }
            catch (Exception)
            {
                // Fall back to standard deserialization when the hook throws.
            }
        }

        try
        {
            var element = JsonSerializer.SerializeToElement(
                normalized,
                normalized?.GetType() ?? typeof(object),
                JsonSerializerOptions.Web);
            var deserialized = element.Deserialize(registration.ModelType, JsonSerializerOptions.Web);
            if (deserialized is not null && registration.ModelType.IsInstanceOfType(deserialized))
            {
                model = deserialized;
                return true;
            }
        }
        catch (Exception)
        {
            return false;
        }

        return false;
    }

    private static object? NormalizeJsonElement(JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                {
                    var result = new Dictionary<string, object?>(StringComparer.Ordinal);
                    foreach (var property in element.EnumerateObject())
                    {
                        result[property.Name] = NormalizeJsonElement(property.Value);
                    }

                    return result;
                }
            case JsonValueKind.Array:
                {
                    var result = new List<object?>();
                    foreach (var item in element.EnumerateArray())
                    {
                        result.Add(NormalizeJsonElement(item));
                    }

                    return result;
                }
            case JsonValueKind.String:
                return element.GetString();
            case JsonValueKind.Number:
                if (element.TryGetInt64(out var signed))
                {
                    return signed;
                }

                if (element.TryGetUInt64(out var unsigned))
                {
                    return unsigned;
                }

                if (element.TryGetDouble(out var number))
                {
                    return number;
                }

                return element.GetRawText();
            case JsonValueKind.True:
                return true;
            case JsonValueKind.False:
                return false;
            default:
                return null;
        }
    }

    private static bool ContainsEncryptedValue(object? value) =>
        value switch
        {
            string text => text.StartsWith(ProtectedPrefix, StringComparison.Ordinal),
            IDictionary<string, object?> dictionary => dictionary.Values.Any(ContainsEncryptedValue),
            IEnumerable enumerable when value is not byte[] => enumerable.Cast<object?>().Any(ContainsEncryptedValue),
            _ => false
        };

    private static bool TryNormalizeBaseline(object? baseline, out object? normalized)
    {
        try
        {
            normalized = NormalizeValue(baseline);
            return true;
        }
        catch (Exception)
        {
            normalized = null;
            return false;
        }
    }

    internal enum HydrationOutcome
    {
        Skipped,
        Hydrated,
        Malformed
    }

    internal readonly record struct HydrationResult(
        HydrationOutcome Outcome,
        object? Value = null,
        bool HasBaseline = false,
        object? Baseline = null)
    {
        public static HydrationResult Skipped => new(HydrationOutcome.Skipped);
        public static HydrationResult Malformed => new(HydrationOutcome.Malformed);
    }

    internal sealed class Registration
    {
        private readonly Dictionary<Type, HashSet<string>> declaredNamesByType = new();
        private readonly HashSet<string> declaredNames;

        public Registration(string propertyName, Type modelType, HashSet<string> declaredNames)
        {
            PropertyName = propertyName;
            ModelType = modelType;
            this.declaredNames = declaredNames;
            if (modelType.IsInterface)
            {
                TryParseMethod = null;
            }
            else
            {
                TryParseMethod = modelType.GetMethod(
                    "TryParse",
                    BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy,
                    binder: null,
                    types: [typeof(object), modelType.MakeByRefType()],
                    modifiers: null);
                if (TryParseMethod is not null &&
                    (TryParseMethod.ReturnType != typeof(bool) ||
                     TryParseMethod.IsGenericMethodDefinition ||
                     TryParseMethod.ContainsGenericParameters))
                {
                    TryParseMethod = null;
                }
            }

            lock (declaredNamesByType)
            {
                declaredNamesByType[modelType] = declaredNames;
            }
        }

        public string PropertyName { get; }
        public Type ModelType { get; }
        public MethodInfo? TryParseMethod { get; }

        public HashSet<string> GetDeclaredNames(Type runtimeType)
        {
            lock (declaredNamesByType)
            {
                if (declaredNamesByType.TryGetValue(runtimeType, out var names))
                {
                    return names;
                }
            }

            HashSet<string> computed;
            if (runtimeType == ModelType)
            {
                computed = declaredNames;
            }
            else
            {
                try
                {
                    computed = new HashSet<string>(
                        JsonSerializerOptions.Web.GetTypeInfo(runtimeType).Properties.Select(property => property.Name),
                        StringComparer.OrdinalIgnoreCase);
                }
                catch (Exception)
                {
                    computed = declaredNames;
                }
            }

            lock (declaredNamesByType)
            {
                declaredNamesByType[runtimeType] = computed;
            }

            return computed;
        }
    }

    private sealed class Snapshot
    {
        public Snapshot(
            Dictionary<string, Registration> byName,
            Dictionary<Type, Registration> byType,
            IReadOnlyDictionary<string, Type> models)
        {
            ByName = byName;
            ByType = byType;
            Models = models;
        }

        public Dictionary<string, Registration> ByName { get; }
        public Dictionary<Type, Registration> ByType { get; }
        public IReadOnlyDictionary<string, Type> Models { get; }
    }
}
