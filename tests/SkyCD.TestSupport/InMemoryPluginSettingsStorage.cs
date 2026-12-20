using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Text.Json;
using System.Text.Json.Serialization;
using SkyCD.SDK.Collections;
using SkyCD.SDK.Services;
using SkyCD.SDK.Models;

namespace SkyCD.TestSupport;

/// <summary>In-memory typed plugin database used by tests and previews.</summary>
public sealed class InMemoryPluginSettingsStorage(string pluginId = "") : IPluginDatabaseService
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };
    private readonly ConcurrentDictionary<Type, object> settings = new();
    private readonly ConcurrentDictionary<string, object> collections = new(StringComparer.Ordinal);
    public string PluginId { get; } = pluginId;

    public IPluginSettingsCollection<TSettings, TId> GetSettingsCollection<TSettings, TId>()
        where TSettings : class, IModel<TId>, new() where TId : notnull =>
        (IPluginSettingsCollection<TSettings, TId>)settings.GetOrAdd(typeof(TSettings), _ => new SettingsCollection<TSettings, TId>());

    public IPluginCollection<TRecord, TId> GetCollection<TRecord, TId>(string name)
        where TRecord : class, IModel<TId> where TId : notnull =>
        (IPluginCollection<TRecord, TId>)collections.GetOrAdd(name, _ => new DataCollection<TRecord, TId>(name));

    public IPluginTemporaryCollection<TRecord, TId> CreateTemporaryCollection<TRecord, TId>(string name)
        where TRecord : class, IModel<TId> where TId : notnull => new DataCollection<TRecord, TId>(name);

    private static T Deserialize<T>(string json) => JsonSerializer.Deserialize<T>(json, JsonOptions)!;
    private static string Serialize<T>(T model) => JsonSerializer.Serialize(model, JsonOptions);

    private sealed class SettingsCollection<T, TId> : IPluginSettingsCollection<T, TId>
        where T : class, IModel<TId>, new() where TId : notnull
    {
        private string value = Serialize(new T());
        public event EventHandler<T>? Changed;
        private IQueryable<T> Query => new[] { Get() }.AsQueryable();
        public Type ElementType => typeof(T);
        public Expression Expression => Query.Expression;
        public IQueryProvider Provider => Query.Provider;
        public IEnumerator<T> GetEnumerator() => Query.GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
        public bool IsReadOnly => false;
        public T Get() => Deserialize<T>(value);
        public void Save(T item)
        {
            var next = Serialize(item);
            if (next == value) return;
            value = next;
            Changed?.Invoke(this, Get());
        }
        public T? FindById(TId id) => EqualityComparer<TId>.Default.Equals(id, Get().Id) ? Get() : null;
        public bool Contains(T item) => FindById(item.Id) is not null;
        public void Add(T item) => Save(item);
        public bool Remove(T item) { if (!Contains(item)) return false; Clear(); return true; }
        public void Clear() => Save(new T());
    }

    private sealed class DataCollection<T, TId>(string name) : IPluginTemporaryCollection<T, TId>
        where T : class, IModel<TId> where TId : notnull
    {
        private readonly ConcurrentDictionary<TId, string> rows = new();
        private bool disposed;
        public string Name { get; } = name;
        public event EventHandler<T>? Changed;
        private IQueryable<T> Query { get { ObjectDisposedException.ThrowIf(disposed, this); return rows.Values.Select(Deserialize<T>).ToList().AsQueryable(); } }
        public Type ElementType => typeof(T);
        public Expression Expression => Query.Expression;
        public IQueryProvider Provider => Query.Provider;
        public IEnumerator<T> GetEnumerator() => Query.GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
        public bool IsReadOnly => false;
        public T? this[TId id]
        {
            get => FindById(id);
            set
            {
                ArgumentNullException.ThrowIfNull(value);
                if (!EqualityComparer<TId>.Default.Equals(value.Id, id)) throw new ArgumentException("The record ID must match the key.", nameof(value));
                Add(value);
            }
        }
        public T? FindById(TId id) { ObjectDisposedException.ThrowIf(disposed, this); return rows.TryGetValue(id, out var value) ? Deserialize<T>(value) : null; }
        public bool Contains(T item) => FindById(item.Id) is not null;
        public void Add(T item)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            var value = Serialize(item);
            if (rows.TryGetValue(item.Id, out var previous) && previous == value) return;
            rows[item.Id] = value;
            Changed?.Invoke(this, Deserialize<T>(value));
        }
        public bool Remove(T item)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (!rows.TryRemove(item.Id, out var value)) return false;
            Changed?.Invoke(this, Deserialize<T>(value));
            return true;
        }
        public void Clear() { foreach (var item in Query.ToArray()) Remove(item); }
        public void Dispose() { if (disposed) return; Clear(); disposed = true; }
    }
}
