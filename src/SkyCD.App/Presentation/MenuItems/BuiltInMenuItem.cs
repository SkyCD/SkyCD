using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.Database.Catalog.Items;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.MenuItems;

internal abstract class BuiltInMenuItem(string commandId, string titleKey, ILocalizationService localizer) : IBuiltInMenuItem
{
    public virtual string CommandId => commandId;
    protected ILocalizationService Localizer => localizer;
    public virtual string Title => Localizer.Get(titleKey);
    public byte[] Icon => [];
    public virtual bool CanExecuteInMenu => true;
    public virtual object? Parameter => null;
    public virtual string? InputGesture => null;
    public virtual string? HotKey => InputGesture;
    public virtual string? Key => null;
    public virtual string? Description => null;
    public virtual object? DisplayIcon => null;
    public virtual bool Enabled => true;
    public virtual bool Checked => false;
    public virtual MenuItemToggleType ToggleType => MenuItemToggleType.None;

    public abstract Task<bool> IsEnabledAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection);
    public abstract Task ExecuteAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection,
        CancellationToken cancellationToken);
}
