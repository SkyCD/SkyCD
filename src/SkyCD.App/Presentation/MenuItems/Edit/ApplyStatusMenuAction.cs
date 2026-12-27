using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.Database.Catalog.Items;
using SkyCD.Presentation.Localization;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.MenuItems.Edit;

internal sealed class ApplyStatusMenuAction(MainWindowViewModel window, string? statusName, object icon, bool enabled)
    : BuiltInMenuItem(statusName is null ? "skycd.clear-status" : $"skycd.apply-status.{statusName}", TextKeys.Default)
{
    public override bool CanExecuteInMenu => Enabled && window.IsDeleteEnabled;
    public override string? Description => statusName is null
        ? LocalizationService.Current.Get("core.menu.commands.clear_status")
        : LocalizationService.Current.Format("core.menu.commands.apply_status", statusName);
    public override string Title => statusName ?? base.Title;
    public override object? Parameter => statusName;
    public override object? DisplayIcon => icon;
    public override bool Enabled => enabled;

    public override Task<bool> IsEnabledAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection) =>
        Task.FromResult(CanExecuteInMenu);

    public override Task ExecuteAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!CanExecuteInMenu) return Task.CompletedTask;

        window.ApplyBrowserItemStatus(statusName);
        return Task.CompletedTask;
    }
}
