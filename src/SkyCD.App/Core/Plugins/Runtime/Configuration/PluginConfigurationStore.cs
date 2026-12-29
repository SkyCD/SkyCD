using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using SkyCD.SDK.Plugins;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using SkyCD.Database.CouchbaseLite;
using SkyCD.Database.CouchbaseLite.Repository;
using SkyCD.Plugin.Runtime.Documents;
using SkyCD.Plugin.Runtime.Storage;



namespace SkyCD.Plugin.Runtime.Configuration;

/// <summary>
/// Persists typed plugin settings in the shared main plugin table record, keeping each plugin isolated to
/// its own document. Legacy string dictionaries remain readable for existing profiles and migrations.
/// </summary>
public sealed class PluginConfigurationStore(IRepository<PluginConfigurationDocument> repository,
    Action<Action>? afterCommit = null)
{
    private static readonly ConditionalWeakTable<Couchbase.Lite.Database, CollectionChangeSubscriptions<string>> Notifications = new();
    private CollectionChangeSubscriptions<string> NotificationsForDatabase => Notifications.GetOrCreateValue(repository.Collection.Database);
    public event EventHandler<string>? Changed
    {
        add { if (value is not null) NotificationsForDatabase.Add(value); }
        remove { if (value is not null) NotificationsForDatabase.Remove(value); }
    }

    /// <summary>Loads the plugin's typed settings snapshot projected from its shared-table record.</summary>
    public PluginSettingsSnapshot GetSnapshot(string pluginId, Type settingsType)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pluginId);
        ArgumentNullException.ThrowIfNull(settingsType);
        var raw = LoadRaw(pluginId);
        var model = PluginModelSerializer.Deserialize(settingsType, raw);
        return PluginSettingsSnapshot.FromModel(settingsType, model);
    }

    /// <summary>Loads the plugin's typed settings model, returning defaults when none are saved.</summary>
    public TSettings GetSettings<TSettings>(string pluginId) where TSettings : class, new()
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pluginId);
        return PluginModelSerializer.Deserialize<TSettings>(LoadRaw(pluginId));
    }

    /// <summary>Gets the persisted settings as display strings; used by migrations and legacy consumers.</summary>
    public IReadOnlyDictionary<string, string?> GetSettings(string pluginId)
    {
        if (string.IsNullOrWhiteSpace(pluginId))
        {
            return new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        }

        return PluginModelSerializer.ToLegacyStrings(LoadRaw(pluginId));
    }

    /// <summary>Persists one typed settings model as the plugin's shared-table record.</summary>
    public void SaveTypedSettings<TSettings>(string pluginId, TSettings settings)
        where TSettings : class, new()
    {
        ArgumentNullException.ThrowIfNull(settings);
        SaveSnapshot(pluginId, PluginSettingsSnapshot.FromModel(settings));
    }

    /// <summary>Persists one typed settings snapshot, preserving unrelated stored keys.</summary>
    public void SaveSnapshot(string pluginId, PluginSettingsSnapshot settings) =>
        SaveBatch(new Dictionary<string, PluginSettingsSnapshot> { [pluginId] = settings });

    /// <summary>Persists display-string settings; used by migrations and legacy callers.</summary>
    public void SaveSettings(string pluginId, IReadOnlyDictionary<string, string?> settings) =>
        SaveBatch(new Dictionary<string, IReadOnlyDictionary<string, string?>> { [pluginId] = settings });

    public void SaveBatch(IReadOnlyDictionary<string, PluginSettingsSnapshot> settings) =>
        SaveBatch(settings, static () => { });

    public void SaveBatch(IReadOnlyDictionary<string, PluginSettingsSnapshot> settings, Action beforeCommit) =>
        SaveBatchCore(settings, (raw, values) => MergeSnapshot(raw, values), beforeCommit);

    public void SaveBatch(IReadOnlyDictionary<string, IReadOnlyDictionary<string, string?>> settings) =>
        SaveBatch(settings, static () => { });

    public void SaveBatch(IReadOnlyDictionary<string, IReadOnlyDictionary<string, string?>> settings, Action beforeCommit) =>
        SaveBatchCore(settings, (raw, values) =>
        {
            foreach (var (key, value) in values)
            {
                if (!string.IsNullOrWhiteSpace(key)) SetRawValue(raw, key, value is null ? null : JsonValue.Create(value));
            }
        }, beforeCommit);

    private void SaveBatchCore<T>(IReadOnlyDictionary<string, T> settings, Action<JsonObject, T> merge, Action beforeCommit)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(beforeCommit);
        if (settings.Count == 0) { beforeCommit(); return; }
        var changed = new List<string>();
        DatabaseGate.InBatch(repository.Collection.Database, () =>
        {
            foreach (var (id, values) in settings)
            {
                ArgumentException.ThrowIfNullOrWhiteSpace(id);
                ArgumentNullException.ThrowIfNull(values);
                var previous = LoadRaw(id);
                var raw = (JsonObject)previous.DeepClone();
                merge(raw, values);
                if (JsonNode.DeepEquals(previous, raw)) continue;
                SaveRaw(id, raw);
                changed.Add(id);
            }
            beforeCommit();
        });
        foreach (var id in changed) Publish(id);
    }

    public void ClearSettings(string pluginId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pluginId);
        var changed = false;
        DatabaseGate.InBatch(repository.Collection.Database, () =>
        {
            if (LoadRaw(pluginId).Count == 0) return;
            SaveRaw(pluginId, new JsonObject());
            changed = true;
        });
        if (changed) Publish(pluginId);
    }

    private void Publish(string pluginId)
    {
        if (afterCommit is null)
            NotificationsForDatabase.Publish(this, pluginId);
        else
            afterCommit(() => NotificationsForDatabase.Publish(this, pluginId));
    }

    private JsonObject LoadRaw(string pluginId)
    {
        var document = repository.Get(pluginId);
        return PluginModelSerializer.ToJsonObject(document?.Settings);
    }

    private void SaveRaw(string pluginId, JsonObject raw)
    {
        repository.Save(pluginId, new PluginConfigurationDocument
        {
            Id = pluginId,
            Settings = PluginModelSerializer.ToNativeObject(raw),
            UpdatedAt = DateTimeOffset.UtcNow
        });
    }

    private static void MergeSnapshot(JsonObject raw, PluginSettingsSnapshot snapshot)
    {
        foreach (var (key, value) in snapshot.Values)
        {
            SetRawValue(raw, key, value?.DeepClone());
        }
    }

    private static void SetRawValue(JsonObject raw, string key, JsonNode? value)
    {
        var previousKeys = raw.Select(static pair => pair.Key)
            .Where(existing => string.Equals(existing, key, StringComparison.OrdinalIgnoreCase))
            .ToArray();
        foreach (var previous in previousKeys)
        {
            raw.Remove(previous);
        }

        raw[key] = value;
    }

    private static string ComputeRevision(IReadOnlyDictionary<string, string?> settings)
    {
        if (settings.Count == 0)
        {
            return string.Empty;
        }

        var canonical = string.Join('\n', settings
            .Where(static setting => !string.IsNullOrWhiteSpace(setting.Key))
            .OrderBy(static setting => setting.Key, StringComparer.Ordinal)
            .Select(static setting => setting.Key + '=' + setting.Value));
        return Convert.ToHexString(SHA256.HashData(Encoding.Unicode.GetBytes(canonical))).ToLowerInvariant();
    }
}
