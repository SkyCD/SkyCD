using System;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Capabilities.Catalog;

namespace SkyCD.Presentation.ViewModels;

/// <summary>Registers a host-owned Properties view through the same contract as plugin tabs.</summary>
internal sealed class CorePropertiesTab(string key, Func<string> title, int order,
    Func<bool> isVisible, Func<object> content, Func<bool> isChanged, Action commit) : ICatalogItemPropertiesTab
{
    public string Key { get; } = key;
    public string Title => title();
    public int Order { get; } = order;
    internal bool IsVisible => isVisible();

    public ICatalogItemPropertiesTabInstance CreateTab() => new Instance(content, isChanged, commit);

    private sealed class Instance(Func<object> createContent, Func<bool> isChanged, Action commit) : ICatalogItemPropertiesTabInstance
    {
        private object? content;
        public object Content => content ??= createContent();
        public bool IsChanged => isChanged();
        public Task CommitAsync(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            commit();
            return Task.CompletedTask;
        }
    }
}
