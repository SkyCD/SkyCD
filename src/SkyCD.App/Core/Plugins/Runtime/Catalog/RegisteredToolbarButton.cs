using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.UI.Menu;
using SkyCD.SDK.UI.Toolbars;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.Database.Catalog.Items;

namespace SkyCD.Plugin.Host.Catalog;

/// <summary>Captures plugin button metadata during guarded discovery.</summary>
internal sealed class RegisteredToolbarButton(IToolbarButton button) : IToolbarButton
{
    public string CommandId { get; } = button.CommandId;
    public string Title { get; } = button.Title;
    public string? Description { get; } = button.Description;
    public byte[] Icon { get; } = button.Icon;

    internal bool IsChecked => button is IToggleableMenuItem { IsActivated: true };
    internal bool IsToggle => button is IToggleableMenuItem;
    public Task<bool> IsEnabledAsync(ICatalog activeCatalog, IReadOnlyCollection<CatalogItem> selectedCatalogItems) =>
        button.IsEnabledAsync(activeCatalog, selectedCatalogItems);
    public Task<bool> IsVisibleAsync(ICatalog activeCatalog, IReadOnlyCollection<CatalogItem> selectedCatalogItems) =>
        button.IsVisibleAsync(activeCatalog, selectedCatalogItems);

    public Task ExecuteAsync(ICatalog activeCatalog, IReadOnlyCollection<CatalogItem> selectedCatalogItems,
        CancellationToken cancellationToken = default) =>
        button.ExecuteAsync(activeCatalog, selectedCatalogItems, cancellationToken);
}
