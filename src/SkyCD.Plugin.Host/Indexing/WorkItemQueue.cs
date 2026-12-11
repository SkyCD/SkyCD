using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using SkyCD.SDK.Capabilities.Indexing;

namespace SkyCD.Plugin.Host.Indexing;

internal sealed class WorkItemQueue : IIndexWorkItemQueue, IAsyncDisposable
{
    private readonly List<IndexWorkItemSet> sets = [];

    public void Enqueue(IndexWorkItemSet items) => sets.Add(items);

    public IndexWorkItemSet CreateSet() => new(sets.SelectMany(set => set.Items).ToArray(), DisposeAsync);

    public async ValueTask DisposeAsync()
    {
        var owned = sets.ToArray();
        sets.Clear();
        foreach (var set in owned)
            await set.DisposeAsync().ConfigureAwait(false);
    }
}
