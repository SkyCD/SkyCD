using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.Database.Catalog.Items;
using SkyCD.Presentation.Localization;
using SkyCD.Presentation.ViewModels;
using SkyCD.UI.Localization;
using Avalonia.Controls;

namespace SkyCD.Presentation.MenuItems.Sources;

internal sealed class KeepUpdatedMenuAction(MainWindowViewModel window, string folderId, bool isChecked, bool isCaptureFolder)
    : BuiltInMenuItem("skycd.keep-updated", AppUiKeys.InternetSourceKeepUpdated)
{
    public override string? Description => LocalizationService.Current.Get(isCaptureFolder
        ? "core.menu.commands.capture_pause"
        : "core.menu.commands.internet_source_refresh");
    public override object? Parameter => folderId;
    public override MenuItemToggleType ToggleType => MenuItemToggleType.CheckBox;
    public override bool Checked => isChecked;

    public override Task<bool> IsEnabledAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection) =>
        Task.FromResult(CanExecuteInMenu);

    public override Task ExecuteAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (isCaptureFolder)
        {
            window.ToggleCapturePaused(folderId);
            return Task.CompletedTask;
        }

        return window.ToggleInternetSourceRefresh(folderId);
    }
}
