using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using SkyCD.SDK.Capabilities.Storage;
using SkyCD.SDK.Services;
using SkyCD.SDK.Models;

namespace SkyCD.TestSupport;

/// <summary>In-memory typed plugin database used by tests and previews.</summary>
public sealed class InMemoryPluginSettingsStorage : IPluginDatabaseService
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly ConcurrentDictionary<string, string> settings = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, ConcurrentDictionary<string, string>> tables =
        new(StringComparer.Ordinal);

    public InMemoryPluginSettingsStorage()
    {
    }

    public InMemoryPluginSettingsStorage(string pluginId)
    {
        PluginId = pluginId;
    }

    public string PluginId { get; } = string.Empty;

    public IPluginSettingsRepository<TSettings> OpenMainTable<TSettings>() where TSettings : class, IModel, new() =>
        new InMemorySettingsRepository<TSettings>(this);

    public IPluginTableRepository<TRecord> OpenTable<TRecord>(string name) where TRecord : class, IPluginRecord
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return new InMemoryTableRepository<TRecord>(tables.GetOrAdd(name, static _ => new(StringComparer.Ordinal)));
    }

    public IPluginTemporaryTableRepository<TRecord> CreateTemporaryTable<TRecord>(string name)
        where TRecord : class, IPluginRecord
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return new InMemoryTableRepository<TRecord>(new ConcurrentDictionary<string, string>(StringComparer.Ordinal));
    }

    private string ReadSettings<TSettings>() where TSettings : class, IModel, new() =>
        settings.GetValueOrDefault(typeof(TSettings).FullName!) ?? JsonSerializer.Serialize(new TSettings(), JsonOptions);

    private void WriteSettings<TSettings>(TSettings value) where TSettings : class, IModel, new() =>
        settings[typeof(TSettings).FullName!] = JsonSerializer.Serialize(value, JsonOptions);

    private sealed class InMemorySettingsRepository<TSettings>(InMemoryPluginSettingsStorage storage)
        : IPluginSettingsRepository<TSettings> where TSettings : class, IModel, new()
    {
        public TSettings Get() => JsonSerializer.Deserialize<TSettings>(storage.ReadSettings<TSettings>(), JsonOptions)
            ?? new TSettings();

        public void Save(TSettings value)
        {
            ArgumentNullException.ThrowIfNull(value);
            storage.WriteSettings(value);
        }
    }

    private sealed class InMemoryTableRepository<TRecord>(ConcurrentDictionary<string, string> records)
        : IPluginTemporaryTableRepository<TRecord> where TRecord : class, IPluginRecord
    {
        private readonly object gate = new();
        private bool disposed;

        public string Name => typeof(TRecord).Name;

        public IQueryable<TRecord> Query()
        {
            lock (gate)
            {
                ThrowIfDisposed();
                return records.Values.Select(Deserialize).ToList().AsQueryable();
            }
        }

        public TRecord? Get(string id)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(id);
            lock (gate)
            {
                ThrowIfDisposed();
                return records.TryGetValue(id, out var json) ? Deserialize(json) : null;
            }
        }

        public IReadOnlyList<TRecord> GetAll()
        {
            lock (gate)
            {
                ThrowIfDisposed();
                return records.Values.Select(Deserialize).ToArray();
            }
        }

        public void Upsert(TRecord record)
        {
            ArgumentNullException.ThrowIfNull(record);
            ArgumentException.ThrowIfNullOrWhiteSpace(record.Id);
            lock (gate)
            {
                ThrowIfDisposed();
                records[record.Id] = JsonSerializer.Serialize(record, JsonOptions);
            }
        }

        public bool Delete(string id)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(id);
            lock (gate)
            {
                ThrowIfDisposed();
                return records.TryRemove(id, out _);
            }
        }

        public void Dispose()
        {
            lock (gate)
            {
                if (disposed)
                {
                    return;
                }

                disposed = true;
                records.Clear();
            }
        }

        private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(disposed, this);

        private static TRecord Deserialize(string json) =>
            JsonSerializer.Deserialize<TRecord>(json, JsonOptions)
            ?? throw new InvalidOperationException("Stored plugin record could not be read.");
    }
}
