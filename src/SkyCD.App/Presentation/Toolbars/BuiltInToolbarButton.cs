using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.Database.Catalog.Items;
using SkyCD.SDK.UI.Toolbars;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.Toolbars;

internal abstract class BuiltInToolbarButton(
    string commandId, string categoryKey, string titleKey, byte[] icon, ILocalizationService localizer) : IToolbarButton
{
    public string CommandId => commandId;
    public virtual string? Description => null;
    public byte[] Icon => icon;
    public string Title => Localizer.Get(titleKey);
    protected ILocalizationService Localizer => localizer;
    internal abstract bool CanExecute { get; }
    internal string Category => MnemonicText.Strip(Localizer.Get(categoryKey));
    internal virtual Type ExecutionType => GetType();
    internal virtual bool IsChecked => false;
    internal virtual bool IsToggle => false;

    public Task ExecuteAsync(ICatalog catalog, CancellationToken cancellationToken) =>
        ExecuteAsync(catalog, [], cancellationToken);

    public abstract Task ExecuteAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection,
        CancellationToken cancellationToken);

    public Task<bool> IsEnabledAsync(ICatalog catalog) => IsEnabledAsync(catalog, []);

    public abstract Task<bool> IsEnabledAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection);
}
