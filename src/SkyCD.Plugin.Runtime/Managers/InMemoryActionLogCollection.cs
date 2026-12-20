using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using SkyCD.SDK.Collections;
using SkyCD.SDK.Models;
using SkyCD.SDK.Plugins;

namespace SkyCD.Plugin.Runtime.Managers;

internal sealed class InMemoryActionLogCollection : IActionLogCollection
{
    private readonly List<IActionLogItem> entries = new();

    public event EventHandler<IActionLogItem>? Changed;

    internal void AppendRange(IEnumerable<IActionLogItem> actions)
    {
        var recorded = actions.ToArray();
        entries.AddRange(recorded);
        if (Changed is not { } handlers) return;
        foreach (var action in recorded)
        {
            foreach (EventHandler<IActionLogItem> handler in handlers.GetInvocationList())
            {
                try { handler(this, action); }
                catch (Exception exception) { PluginFailure.Publish(handler.Method.DeclaringType ?? typeof(InMemoryActionLogCollection), "action-log", exception); }
            }
        }
    }

    public IActionLogItem? FindById(string id) => entries.SingleOrDefault(entry => entry.Id == id);
    public Type ElementType => typeof(IActionLogItem);
    public Expression Expression => entries.AsQueryable().Expression;
    public IQueryProvider Provider => entries.AsQueryable().Provider;
    public IEnumerator<IActionLogItem> GetEnumerator() => entries.GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
