using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.Database.Catalog.Items;
using SkyCD.Presentation.Localization;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.Menus.Context.Tree;

internal sealed class ExpandFolderMenuItem(ILocalizationService localizer, MainWindowViewModel catalogViewModel)
    : BuiltInMenuItem("skycd.expand", TextKeys.Expand, "skycd.tree", localizer)
{
    public override bool CanExecuteInMenu => catalogViewModel.CanExpandSelection("tree");
    public override string? Description => Localizer.Get("core.menu.commands.expand");
    public override object? Parameter => "tree";

    public override Task ExecuteAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!CanExecuteInMenu) return Task.CompletedTask;

        ExpandFolder("tree");
        return Task.CompletedTask;
    }

    public override Task<bool> IsEnabledAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection) =>
        Task.FromResult(CanExecuteInMenu);

    internal void ExpandFolder(string? pane)
    {
        if (catalogViewModel.TryResolveContextNode(pane, out var target))
        {
            target.IsExpanded = true;
            catalogViewModel.SelectedTreeNode = target;
            catalogViewModel.ShowTransientStatus(Localizer.Format(TextKeys.Expanded, target.Title));
        }
    }
}
