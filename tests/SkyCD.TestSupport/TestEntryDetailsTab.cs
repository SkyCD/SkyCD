using System;
using SkyCD.SDK.UI.Catalog.PropertiesTabs;

namespace SkyCD.TestSupport;

public sealed class TestEntryDetailsTab(Func<object> createContent, Action? dispose = null) : ICatalogItemPropertiesTabInstance
{
    private object? content;

    public object Content => content ??= createContent();

    public void Dispose() => dispose?.Invoke();
}
