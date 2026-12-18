using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using SkyCD.Database.CouchbaseLite;
using SkyCD.Database.CouchbaseLite.Repository;
using SkyCD.Plugin.Runtime.Documents;
using SkyCD.Plugin.Runtime.Storage;
using SkyCD.SDK.Capabilities;
using SkyCD.SDK.Models;

namespace SkyCD.Plugin.Runtime.Configuration;

/// <summary>
/// Persists typed plugin settings in the shared main plugin table record, keeping each plugin isolated to
/// its own document. Legacy string dictionaries remain readable for existing profiles and migrations.
/// </summary>
public sealed class PluginConfigurationStore(IRepository<PluginConfigurationDocument> repository)
{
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
    public TSettings GetSettings<TSettings>(string pluginId) where TSettings : class, IModel, new()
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
        where TSettings : class, IModel, new()
    {
        ArgumentNullException.ThrowIfNull(settings);
        SaveSnapshot(pluginId, PluginSettingsSnapshot.FromModel(settings));
    }

    /// <summary>Persists one typed settings snapshot, preserving unrelated stored keys.</summary>
    public void SaveSnapshot(string pluginId, PluginSettingsSnapshot settings)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pluginId);
        ArgumentNullException.ThrowIfNull(settings);
        var raw = LoadRaw(pluginId);
        MergeSnapshot(raw, settings);
        SaveRaw(pluginId, raw);
    }

    /// <summary>Persists display-string settings; used by migrations and legacy callers.</summary>
    public void SaveSettings(string pluginId, IReadOnlyDictionary<string, string?> settings)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pluginId);
        ArgumentNullException.ThrowIfNull(settings);
        var raw = LoadRaw(pluginId);
        foreach (var (key, value) in settings)
        {
            if (!string.IsNullOrWhiteSpace(key))
            {
                SetRawValue(raw, key, value is null ? null : JsonValue.Create(value));
            }
        }

        SaveRaw(pluginId, raw);
    }

    /// <summary>Persists all validated typed Options snapshots atomically.</summary>
    public void SaveBatch(IReadOnlyDictionary<string, PluginSettingsSnapshot> settings)
    {
        SaveBatch(settings, static () => { });
    }

    /// <summary>Persists a typed batch and runs a final commit action before the transaction completes.</summary>
    public void SaveBatch(IReadOnlyDictionary<string, PluginSettingsSnapshot> settings, Action beforeCommit)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(beforeCommit);
        if (settings.Count == 0)
        {
            beforeCommit();
            return;
        }

        DatabaseGate.InBatch(repository.Collection.Database, () =>
        {
            foreach (var (id, values) in settings)
            {
                SaveSnapshot(id, values);
            }

            beforeCommit();
        });
    }

    /// <summary>Persists all validated legacy drafts atomically, leaving existing settings intact on failure.</summary>
    public void SaveBatch(IReadOnlyDictionary<string, IReadOnlyDictionary<string, string?>> settings)
    {
        SaveBatch(settings, static () => { });
    }

    /// <summary>Persists a legacy batch and runs a final commit action before the transaction completes.</summary>
    public void SaveBatch(IReadOnlyDictionary<string, IReadOnlyDictionary<string, string?>> settings,
        Action beforeCommit)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(beforeCommit);
        if (settings.Count == 0)
        {
            beforeCommit();
            return;
        }

        DatabaseGate.InBatch(repository.Collection.Database, () =>
        {
            foreach (var (id, values) in settings)
            {
                SaveSettings(id, values);
            }

            beforeCommit();
        });
    }

    /// <summary>
    /// Applies persisted typed settings to every settings consumer contract implemented by one capability and
    /// returns the stable digest of the plugin's stored settings, or empty when none are stored.
    /// </summary>
    public string ApplyConsumerSettings(string pluginId, IPluginCapability capability)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pluginId);
        ArgumentNullException.ThrowIfNull(capability);
        var contracts = PluginConfigurationReflection.GetConsumerContracts(capability.GetType());
        if (contracts.Count == 0)
        {
            return string.Empty;
        }

        foreach (var settingsType in contracts)
        {
            var snapshot = GetSnapshot(pluginId, settingsType);
            PluginConfigurationReflection.ApplySettings(capability, settingsType, snapshot.ToObject());
        }

        return ComputeRevision(GetSettings(pluginId));
    }

    /// <summary>Removes the persisted settings of the given plugin while keeping its shared-table record.</summary>
    public void ClearSettings(string pluginId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pluginId);
        var document = repository.Get(pluginId);
        if (document is null)
        {
            return;
        }

        repository.Save(pluginId, new PluginConfigurationDocument
        {
            Id = pluginId,
            Settings = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase),
            UpdatedAt = DateTimeOffset.UtcNow
        });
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
