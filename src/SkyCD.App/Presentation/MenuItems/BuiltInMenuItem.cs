using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using Avalonia.Controls;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.Database.Catalog.Items;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.MenuItems;

internal abstract class BuiltInMenuItem(string commandId, ICommand command, string titleKey) : IBuiltInMenuItem
{
    public string CommandId => commandId;
    public virtual string Title => LocalizationService.Current.Get(titleKey);
    public byte[] Icon => [];
    public ICommand Command => command;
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
