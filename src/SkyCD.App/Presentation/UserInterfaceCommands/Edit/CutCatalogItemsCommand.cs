using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.Database.Catalog.Items;
using SkyCD.Presentation.Localization;
using SkyCD.UI.Localization;
using SkyCD.Presentation.Menus.Items;

namespace SkyCD.Presentation.UserInterfaceCommands.Edit;

internal sealed class CutCatalogItemsCommand(ILocalizationService localizer, MainWindowViewModel catalogViewModel)
    : BuiltInMenuItem("skycd.cut", TextKeys.CutMenu, "skycd.tree", localizer)
{
    public override bool CanExecuteInMenu => catalogViewModel.IsCutEnabled;
    public override string? Description => Localizer.Get("core.menu.commands.cut");
    public override string? InputGesture => "Ctrl+X";

    public override Task ExecuteAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!CanExecuteInMenu) return Task.CompletedTask;

        CutSelectionToClipboard();
        return Task.CompletedTask;
    }

    public override Task<bool> IsEnabledAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection) =>
        Task.FromResult(CanExecuteInMenu);

    internal void CutSelectionToClipboard()
    {
        if (catalogViewModel.SelectedBrowserItem is { } selected)
        {
            catalogViewModel.ClipboardItem = selected;
            catalogViewModel.ShowTransientStatus(Localizer.Format(TextKeys.Cut, selected.Name));
        }
    }
}
