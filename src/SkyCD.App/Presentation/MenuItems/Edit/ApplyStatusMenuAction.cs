using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.Database.Catalog.Items;
using SkyCD.Presentation.Localization;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.MenuItems.Edit;

internal sealed class ApplyStatusMenuAction(ILocalizationService localizer, MainWindowViewModel window, ApplyStatusMenuAction.Status status)
    : BuiltInMenuItem(status.Name is null ? "skycd.clear-status" : $"skycd.apply-status.{status.Name}", TextKeys.Default, localizer)
{
    internal sealed record Status(string? Name, object Icon, bool Enabled);

    public override bool CanExecuteInMenu => Enabled && window.IsDeleteEnabled;
    public override string? Description => status.Name is null
        ? Localizer.Get("core.menu.commands.clear_status")
        : Localizer.Format("core.menu.commands.apply_status", status.Name);
    public override string Title => status.Name ?? base.Title;
    public override object? Parameter => status.Name;
    public override object? DisplayIcon => status.Icon;
    public override bool Enabled => status.Enabled;

    public override Task<bool> IsEnabledAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection) =>
        Task.FromResult(CanExecuteInMenu);

    public override Task ExecuteAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!CanExecuteInMenu) return Task.CompletedTask;

        window.ApplyBrowserItemStatus(status.Name);
        return Task.CompletedTask;
    }
}
