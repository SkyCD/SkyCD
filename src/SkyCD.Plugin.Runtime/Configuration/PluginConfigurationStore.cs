using System;
using System.Collections.Generic;
using System.Linq;
using SkyCD.Database.CouchbaseLite;
using SkyCD.Database.CouchbaseLite.Repository;
using SkyCD.Plugin.Runtime.Documents;

namespace SkyCD.Plugin.Runtime.Configuration;

/// <summary>
/// Persists plugin configuration settings between host sessions.
/// </summary>
public sealed class PluginConfigurationStore(IRepository<PluginConfigurationDocument> repository)
{
    /// <summary>
    /// Gets the settings currently persisted for the given plugin.
    /// </summary>
    public IReadOnlyDictionary<string, string?> GetSettings(string pluginId)
    {
        if (string.IsNullOrWhiteSpace(pluginId))
        {
            return new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        }

        var document = repository.Get(pluginId);
        return document is null ? GetLegacyTranslationSettings(pluginId) : ReadSettings(document);
    }

    private IReadOnlyDictionary<string, string?> GetLegacyTranslationSettings(string pluginId)
    {
        string[] keys = pluginId switch
        {
            "skycd.autotranslation.google" => ["google.apiKey"],
            "skycd.autotranslation.deepl" => ["deepl-free.apiKey", "deepl-pro.apiKey"],
            "skycd.autotranslation.microsoft" => ["azure.apiKey", "azure.region"],
            _ => []
        };
        if (keys.Length == 0)
        {
            return new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        }

        var legacy = ReadSettings(repository.Get("skycd.translation"));
        var result = legacy.Where(setting => keys.Contains(setting.Key, StringComparer.OrdinalIgnoreCase))
            .ToDictionary(setting => setting.Key, setting => setting.Value, StringComparer.OrdinalIgnoreCase);
        if (legacy.GetValueOrDefault("backend") is { } backend &&
            (keys.Contains(backend + ".apiKey") || (pluginId == "skycd.autotranslation.google" && backend == "google-web")))
        {
            result["backend"] = backend;
        }

        return result;
    }

    private static IReadOnlyDictionary<string, string?> ReadSettings(PluginConfigurationDocument? document) =>
        document?.Settings?.Where(static setting => !string.IsNullOrWhiteSpace(setting.Key))
            .ToDictionary(static setting => setting.Key, static setting => setting.Value?.ToString(),
                StringComparer.OrdinalIgnoreCase)
        ?? new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Persists the settings accepted by the user for the given plugin.
    /// </summary>
    public void SaveSettings(string pluginId, IReadOnlyDictionary<string, string?> settings)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pluginId);
        ArgumentNullException.ThrowIfNull(settings);

        var stored = settings
            .Where(static setting => !string.IsNullOrWhiteSpace(setting.Key))
            .ToDictionary(
                static setting => setting.Key,
                static setting => (object?)setting.Value,
                StringComparer.OrdinalIgnoreCase);

        repository.Save(pluginId, new PluginConfigurationDocument
        {
            Id = pluginId,
            Settings = stored,
            UpdatedAt = DateTimeOffset.UtcNow
        });
    }

    /// <summary>Persists all validated Options drafts atomically, leaving existing settings intact on failure.</summary>
    public void SaveBatch(IReadOnlyDictionary<string, IReadOnlyDictionary<string, string?>> settings)
    {
        SaveBatch(settings, static () => { });
    }

    /// <summary>Persists a batch and runs a final commit action before the database transaction completes.</summary>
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
            foreach (var (id, values) in settings) SaveSettings(id, values);
            beforeCommit();
        });
    }

    /// <summary>
    /// Removes the persisted settings of the given plugin.
    /// </summary>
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
}
