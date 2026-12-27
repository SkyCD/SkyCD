using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.Database.Catalog.Items;
using SkyCD.Presentation.Localization;
using SkyCD.Presentation.ViewModels;
using Avalonia.Controls;

namespace SkyCD.Presentation.MenuItems.Sources;

internal sealed class KeepUpdatedMenuAction(MainWindowViewModel window, string folderId, bool isChecked, bool isCaptureFolder)
    : BuiltInMenuItem("skycd.keep-updated", AppUiKeys.InternetSourceKeepUpdated)
{
    public override ICommand Command => isCaptureFolder
        ? (ICommand)window.ToggleCapturePausedCommand
        : window.ToggleInternetSourceRefreshCommand;
    public override object? Parameter => folderId;
    public override MenuItemToggleType ToggleType => MenuItemToggleType.CheckBox;
    public override bool Checked => isChecked;

    public override Task<bool> IsEnabledAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection) =>
        Task.FromResult(Command.CanExecute(Parameter));

    public override Task ExecuteAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (isCaptureFolder)
        {
            if (window.ToggleCapturePausedCommand.CanExecute(folderId))
            {
                window.ToggleCapturePausedCommand.Execute(folderId);
            }

            return Task.CompletedTask;
        }

        return window.ToggleInternetSourceRefreshCommand.CanExecute(folderId)
            ? window.ToggleInternetSourceRefreshCommand.ExecuteAsync(folderId)
            : Task.CompletedTask;
    }
}
