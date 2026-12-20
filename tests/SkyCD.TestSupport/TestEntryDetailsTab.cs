using System;
using SkyCD.SDK.Capabilities.Catalog;

namespace SkyCD.TestSupport;

public sealed class TestEntryDetailsTab(Func<object> createContent, Action? dispose = null) : ICatalogItemPropertiesTab
{
    private object? content;

    public object Content => content ??= createContent();

    public void Dispose() => dispose?.Invoke();
}
