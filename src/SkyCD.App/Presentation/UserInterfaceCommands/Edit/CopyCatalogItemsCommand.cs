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

internal sealed class CopyCatalogItemsCommand(ILocalizationService localizer, MainWindowViewModel catalogViewModel)
    : BuiltInMenuItem("skycd.copy", TextKeys.Copy, "skycd.tree", localizer)
{
    public override bool CanExecuteInMenu => catalogViewModel.CanCopy("tree");
    public override string? Description => Localizer.Get("core.menu.commands.copy");
    public override string? HotKey => null;
    public override string? InputGesture => "Ctrl+C";
    public override object? Parameter => "tree";

    public override Task ExecuteAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!CanExecuteInMenu) return Task.CompletedTask;

        CopySelectionToClipboard("tree");
        return Task.CompletedTask;
    }

    public override Task<bool> IsEnabledAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection) =>
        Task.FromResult(CanExecuteInMenu);

    internal void CopySelectionToClipboard(object? targetPane)
    {
        if (catalogViewModel.GetCopyTarget(targetPane) is { } target)
        {
            catalogViewModel.ClipboardItem = target;
            catalogViewModel.ShowTransientStatus(Localizer.Format(TextKeys.Copied, target.Name));
        }
    }
}
