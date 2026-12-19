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

    private static readonly KeyValuePair<string, Type>[] BuiltInItemModels =
    [
        new(KnownPropertyKeys.LiveSourceConfiguration, typeof(ILiveSourceConfigurationModel))
    ];

    private static readonly KeyValuePair<string, Type>[] BuiltInCatalogModels = [];

    private static volatile RegistrySnapshot snapshot = CreateSnapshot(BuiltInItemModels,
        Array.Empty<KeyValuePair<string, Type>>(), BuiltInCatalogModels, Array.Empty<KeyValuePair<string, Type>>());

    public static IReadOnlyDictionary<string, Type> Registrations => snapshot.Item.Models;

    public static IReadOnlyDictionary<string, Type> CatalogRegistrations => snapshot.Catalog.Models;

    public static bool IsRegisteredProperty(string propertyName) => IsRegisteredProperty(propertyName, CatalogPropertyScope.Item);

    public static bool IsRegisteredCatalogProperty(string propertyName) => IsRegisteredProperty(propertyName, CatalogPropertyScope.Catalog);

    public static void SetPluginModels(IEnumerable<KeyValuePair<string, Type>>? pluginModels,
        IEnumerable<KeyValuePair<string, Type>>? catalogPluginModels = null)
    {
        var itemModels = pluginModels?.ToArray() ?? Array.Empty<KeyValuePair<string, Type>>();
        var catalogModels = catalogPluginModels?.ToArray() ?? Array.Empty<KeyValuePair<string, Type>>();
        snapshot = CreateSnapshot(BuiltInItemModels, itemModels, BuiltInCatalogModels, catalogModels);
    }

    public static bool IsRegisteredModelValue(object? value) =>
        IsRegisteredModelValue(value, CatalogPropertyScope.Item);

    public static bool IsRegisteredCatalogModelValue(object? value) =>
        IsRegisteredModelValue(value, CatalogPropertyScope.Catalog);

    public static bool TrySerializeModelValue(object? value, out object? serialized) =>
        TrySerializeModelValue(value, CatalogPropertyScope.Item, out serialized);

    public static bool TrySerializeCatalogModelValue(object? value, out object? serialized) =>
        TrySerializeModelValue(value, CatalogPropertyScope.Catalog, out serialized);

    public static bool TrySerializeModel(
        string? propertyName,
        object? value,
        bool hasStoredBaseline,
        object? storedBaseline,
        out object? serialized) =>
        TrySerializeModel(CatalogPropertyScope.Item, propertyName, value, hasStoredBaseline, storedBaseline, out serialized);

    public static bool TrySerializeCatalogModel(
        string? propertyName,
        object? value,
        bool hasStoredBaseline,
        object? storedBaseline,
        out object? serialized) =>
        TrySerializeModel(CatalogPropertyScope.Catalog, propertyName, value, hasStoredBaseline, storedBaseline, out serialized);

    public static bool TryConvertProperty(string propertyName, object? stored, out object? value) =>
        TryConvertProperty(CatalogPropertyScope.Item, propertyName, stored, out value);

    public static bool TryConvertCatalogProperty(string propertyName, object? stored, out object? value) =>
        TryConvertProperty(CatalogPropertyScope.Catalog, propertyName, stored, out value);

    public static PropertiesCollection SerializeCollectionForStorage(PropertiesCollection source) =>
        SerializeCollection(source, CatalogPropertyScope.Item);

    public static PropertiesCollection SerializeCatalogCollectionForStorage(PropertiesCollection source) =>
        SerializeCollection(source, CatalogPropertyScope.Catalog);

    internal static bool TryGetRegistration(string propertyName, out Registration registration) =>
        TryGetRegistration(CatalogPropertyScope.Item, propertyName, out registration);

    internal static HydrationResult Hydrate(string propertyName, object? stored) =>
        Hydrate(CatalogPropertyScope.Item, propertyName, stored);

    internal static HydrationResult HydrateCatalog(string propertyName, object? stored) =>
        Hydrate(CatalogPropertyScope.Catalog, propertyName, stored);

    private static bool IsRegisteredProperty(string propertyName, CatalogPropertyScope scope) =>
        !string.IsNullOrWhiteSpace(propertyName) && GetScope(scope).ByName.ContainsKey(propertyName);

    private static bool IsRegisteredModelValue(object? value, CatalogPropertyScope scope)
    {
        if (value is null)
        {
            return false;
        }

        var current = GetScope(scope);
        var valueType = value.GetType();
        if (current.ByType.ContainsKey(valueType))
        {
            return true;
        }

        return current.Models.Values.Any(modelType => modelType.IsAssignableFrom(valueType));
    }

    private static bool TrySerializeModelValue(object? value, CatalogPropertyScope scope, out object? serialized) =>
        TrySerializeModel(scope, propertyName: null, value, hasStoredBaseline: false, storedBaseline: null, out serialized);

    private static bool TrySerializeModel(
        CatalogPropertyScope scope,
        string? propertyName,
        object? value,
        bool hasStoredBaseline,
        object? storedBaseline,
        out object? serialized)
    {
        serialized = value;
        if (value is null || !TryResolveRegistration(scope, propertyName, value, out var registration))
        {
            return false;
        }

        try
        {
            var element = JsonSerializer.SerializeToElement(value, value.GetType(), JsonSerializerOptions.Web);
            var graph = NormalizeJsonElement(element);
            if (hasStoredBaseline && graph is not null &&
                TryNormalizeBaseline(storedBaseline, out var normalizedBaseline))
            {
                graph = PreserveUnknownFields(graph, normalizedBaseline,
                    registration.GetDeclaredNames(value.GetType()), registration, value.GetType());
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

    private static object PreserveUnknownFields(object graph, object? baseline, HashSet<string> declaredNames,
        Registration registration, Type runtimeType)
    {
        if (graph is Dictionary<string, object?> output &&
            baseline is Dictionary<string, object?> storedDictionary)
        {
            foreach (var (key, preserved) in storedDictionary)
            {
                if (!declaredNames.Contains(key) && !output.ContainsKey(key))
                {
                    output[key] = preserved;
                }
            }

            return output;
        }

        if (graph is List<object?> outputList &&
            baseline is List<object?> storedList &&
            registration.GetElementDeclaredNames(runtimeType) is { } elementNames)
        {
            var count = Math.Min(outputList.Count, storedList.Count);
            for (var index = 0; index < count; index++)
            {
                if (outputList[index] is Dictionary<string, object?> item &&
                    storedList[index] is Dictionary<string, object?> storedItem)
                {
                    foreach (var (key, preserved) in storedItem)
                    {
                        if (!elementNames.Contains(key) && !item.ContainsKey(key))
                        {
                            item[key] = preserved;
                        }
                    }
                }
            }
        }

        return graph;
    }

    private static bool TryConvertProperty(CatalogPropertyScope scope, string propertyName, object? stored,
        out object? value)
    {
        value = stored;
        var result = Hydrate(scope, propertyName, stored);
        if (result.Outcome != HydrationOutcome.Hydrated)
        {
            return false;
        }

        value = result.Value;
        return true;
    }

    private static PropertiesCollection SerializeCollection(PropertiesCollection source, CatalogPropertyScope scope)
    {
        List<(string Key, object? Value)>? updates = null;
        foreach (var pair in source)
        {
            var hasBaseline = source.TryGetOriginalStoredValue(pair.Key, out var baseline);
            if (TrySerializeModel(scope, pair.Key, pair.Value, hasBaseline, baseline, out var serialized) &&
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

    private static bool TryGetRegistration(CatalogPropertyScope scope, string propertyName, out Registration registration) =>
        GetScope(scope).ByName.TryGetValue(propertyName, out registration!);

    private static HydrationResult Hydrate(CatalogPropertyScope scope, string propertyName, object? stored)
    {
        if (!TryGetRegistration(scope, propertyName, out var registration) ||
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

    private static Snapshot GetScope(CatalogPropertyScope scope) =>
        scope == CatalogPropertyScope.Catalog ? snapshot.Catalog : snapshot.Item;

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

    private static RegistrySnapshot CreateSnapshot(
        IReadOnlyList<KeyValuePair<string, Type>> builtInItemModels,
        IReadOnlyList<KeyValuePair<string, Type>> pluginItemModels,
        IReadOnlyList<KeyValuePair<string, Type>> builtInCatalogModels,
        IReadOnlyList<KeyValuePair<string, Type>> pluginCatalogModels)
    {
        return new RegistrySnapshot(
            CreateScopeSnapshot(builtInItemModels.Concat(pluginItemModels)),
            CreateScopeSnapshot(builtInCatalogModels.Concat(pluginCatalogModels)));
    }

    private static Snapshot CreateScopeSnapshot(IEnumerable<KeyValuePair<string, Type>> models)
    {
        var byName = new Dictionary<string, Registration>(StringComparer.OrdinalIgnoreCase);
        var byType = new Dictionary<Type, Registration>();
        var registered = new Dictionary<string, Type>(StringComparer.OrdinalIgnoreCase);

        foreach (var model in models)
        {
            if (TryCreateRegistration(model.Key, model.Value, out var registration) &&
                byName.TryAdd(registration.PropertyName, registration))
            {
                registered.Add(registration.PropertyName, registration.ModelType);
                byType.TryAdd(registration.ModelType, registration);
            }
        }

        return new Snapshot(byName, byType, new ReadOnlyDictionary<string, Type>(registered));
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

    private static bool TryResolveRegistration(CatalogPropertyScope scope, string? propertyName, object value,
        out Registration registration)
    {
        var current = GetScope(scope);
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

    private enum CatalogPropertyScope
    {
        Item,
        Catalog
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
        private readonly Dictionary<Type, HashSet<string>?> elementDeclaredNamesByType = new();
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

        public HashSet<string>? GetElementDeclaredNames(Type runtimeType)
        {
            lock (elementDeclaredNamesByType)
            {
                if (elementDeclaredNamesByType.TryGetValue(runtimeType, out var names))
                {
                    return names;
                }
            }

            HashSet<string>? computed = null;
            var elementType = FindElementType(runtimeType);
            if (elementType is not null && elementType != typeof(object) &&
                elementType != typeof(string) && !elementType.IsPrimitive)
            {
                try
                {
                    computed = new HashSet<string>(
                        JsonSerializerOptions.Web.GetTypeInfo(elementType).Properties.Select(property => property.Name),
                        StringComparer.OrdinalIgnoreCase);
                }
                catch (Exception)
                {
                    computed = null;
                }
            }

            lock (elementDeclaredNamesByType)
            {
                elementDeclaredNamesByType[runtimeType] = computed;
            }

            return computed;
        }

        private static Type? FindElementType(Type runtimeType)
        {
            foreach (var candidate in new[] { typeof(IList<>), typeof(ICollection<>), typeof(IEnumerable<>) })
            {
                var match = runtimeType.GetInterfaces()
                    .Prepend(runtimeType)
                    .FirstOrDefault(type => type.IsGenericType &&
                        type.GetGenericTypeDefinition() == candidate);
                if (match is not null)
                {
                    return match.GetGenericArguments()[0];
                }
            }

            return null;
        }
    }

    private sealed class RegistrySnapshot
    {
        public RegistrySnapshot(Snapshot item, Snapshot catalog)
        {
            Item = item;
            Catalog = catalog;
        }

        public Snapshot Item { get; }
        public Snapshot Catalog { get; }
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
