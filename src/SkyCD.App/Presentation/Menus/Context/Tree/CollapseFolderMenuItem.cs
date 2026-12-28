using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.Database.Catalog.Items;
using SkyCD.Presentation.Localization;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.Menus.Context.Tree;

internal sealed class CollapseFolderMenuItem(ILocalizationService localizer, MainWindowViewModel catalogViewModel)
    : BuiltInMenuItem("skycd.collapse", TextKeys.Collapse, "skycd.tree", localizer)
{
    public override bool CanExecuteInMenu => catalogViewModel.CanCollapseSelection("tree");
    public override string? Description => Localizer.Get("core.menu.commands.collapse");
    public override object? Parameter => "tree";

    public override Task ExecuteAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!CanExecuteInMenu) return Task.CompletedTask;

        CollapseFolder("tree");
        return Task.CompletedTask;
    }

    public override Task<bool> IsEnabledAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection) =>
        Task.FromResult(CanExecuteInMenu);

    internal void CollapseFolder(string? pane)
    {
        if (catalogViewModel.TryResolveContextNode(pane, out var target))
        {
            target.IsExpanded = false;
            catalogViewModel.SelectedTreeNode = target;
            catalogViewModel.ShowTransientStatus(Localizer.Format(TextKeys.Collapsed, target.Title));
        }
    }
}
