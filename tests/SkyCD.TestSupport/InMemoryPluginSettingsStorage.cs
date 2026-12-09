using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using SkyCD.SDK.Capabilities.Storage;
using SkyCD.SDK.Services;

namespace SkyCD.TestSupport;

public sealed class InMemoryPluginSettingsStorage : IPluginDocumentService
{
    private readonly ConcurrentDictionary<string, IPluginCollection> collections = new(StringComparer.Ordinal);

    public IPluginTemporaryCollection CreateTemporaryCollection(string name) => new InMemoryCollection(name);

    public IPluginCollection OpenCollection(string name) =>
        collections.GetOrAdd(name, static collectionName => new InMemoryCollection(collectionName));

    private sealed class InMemoryCollection(string name) : IPluginTemporaryCollection
    {
        private readonly ConcurrentDictionary<string, PluginDocumentRecord> records = new(StringComparer.Ordinal);

        public string Name { get; } = name;

        public PluginDocumentRecord? Get(string id) => records.GetValueOrDefault(id);

        public IReadOnlyList<PluginDocumentRecord> GetAll() => records.Values.ToArray();

        public void Upsert(string id, IReadOnlyDictionary<string, object?> fields) =>
            records[id] = new PluginDocumentRecord(id, new Dictionary<string, object?>(fields));

        public void Delete(string id) => records.TryRemove(id, out _);

        public void Dispose() => records.Clear();
    }
}
