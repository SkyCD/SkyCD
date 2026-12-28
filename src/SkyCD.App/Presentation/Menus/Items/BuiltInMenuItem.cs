using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.Database.Catalog.Items;
using SkyCD.SDK.UI;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.Menus.Items;

internal abstract class BuiltInMenuItem(string commandId, string titleKey, string location, ILocalizationService localizer) : IBuiltInMenuItem, IUserInterfaceCommand
{
    public virtual bool CanExecuteInMenu => true;
    public virtual bool Checked => false;
    public virtual string CommandId => commandId;
    public virtual string? Description => null;
    public virtual object? DisplayIcon => null;
    public virtual bool Enabled => true;
    public virtual string? HotKey => InputGesture;
    public virtual byte[] Icon => [];
    public virtual string? InputGesture => null;
    public virtual string? Key => null;
    public virtual string Location => location;
    public virtual object? Parameter => null;
    public virtual string Title => Localizer.Get(titleKey);
    public virtual MenuItemToggleType ToggleType => MenuItemToggleType.None;
    protected ILocalizationService Localizer => localizer;

    public abstract Task ExecuteAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection,
        CancellationToken cancellationToken);

    public abstract Task<bool> IsEnabledAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection);
}
