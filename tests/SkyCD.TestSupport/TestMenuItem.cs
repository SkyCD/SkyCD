using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.UI.Menu;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.Database.Catalog.Items;

namespace SkyCD.TestSupport;

public sealed record TestMenuItem(string CommandId, string Title, string Location = "", int Order = 0) : IPositionedMenuItem
{
    public string? Description { get; init; }
    public IReadOnlyCollection<IMenuItem> Submenus { get; init; } = [];
    public byte[] Icon { get; init; } = [];
    public bool SeparatorBefore { get; init; }
    public bool SeparatorAfter { get; init; }
    public Func<ICatalog, IReadOnlyCollection<CatalogItem>, Task<bool>>? Enabled { get; init; }
    public Func<ICatalog, IReadOnlyCollection<CatalogItem>, Task<bool>>? Visible { get; init; }
    public Func<ICatalog, IReadOnlyCollection<CatalogItem>, CancellationToken, Task>? Execute { get; init; }
    public Task<bool> IsEnabledAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection) =>
        Enabled?.Invoke(catalog, selection) ?? Task.FromResult(true);
    public Task<bool> IsVisibleAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection) =>
        Visible?.Invoke(catalog, selection) ?? Task.FromResult(true);
    public Task ExecuteAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection, CancellationToken token = default) =>
        Execute?.Invoke(catalog, selection, token) ?? Task.CompletedTask;
}
