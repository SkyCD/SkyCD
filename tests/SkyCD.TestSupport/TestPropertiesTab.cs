using System;
using SkyCD.SDK.UI.Catalog.PropertiesTabs;

namespace SkyCD.TestSupport;

public sealed class TestPropertiesTab(string key, string title, int order, Func<ICatalogItemPropertiesTabInstance> create) : ICatalogItemPropertiesTab
{
    public string Key { get; } = key;
    public string Title { get; } = title;
    public int Order { get; } = order;
    public ICatalogItemPropertiesTabInstance CreateTab() => create();
}
