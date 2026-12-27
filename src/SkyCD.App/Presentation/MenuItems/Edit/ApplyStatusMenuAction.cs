using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.Database.Catalog.Items;
using SkyCD.Presentation.Localization;

namespace SkyCD.Presentation.MenuItems.Edit;

internal sealed class ApplyStatusMenuAction(MainWindowViewModel window, string? statusName, object icon, bool enabled)
    : BuiltInMenuItem(statusName is null ? "skycd.clear-status" : $"skycd.apply-status.{statusName}", TextKeys.Default)
{
    public override ICommand Command => window.ApplyBrowserItemStatusCommand;
    public override string Title => statusName ?? base.Title;
    public override object? Parameter => statusName;
    public override object? DisplayIcon => icon;
    public override bool Enabled => enabled;

    public override Task<bool> IsEnabledAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection) =>
        Task.FromResult(Enabled && window.ApplyBrowserItemStatusCommand.CanExecute(statusName));

    public override Task ExecuteAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (Enabled && window.ApplyBrowserItemStatusCommand.CanExecute(statusName))
        {
            window.ApplyBrowserItemStatusCommand.Execute(statusName);
        }

        return Task.CompletedTask;
    }
}
