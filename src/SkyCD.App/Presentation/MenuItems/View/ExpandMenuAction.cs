using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.Database.Catalog.Items;
using SkyCD.Presentation.Localization;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.MenuItems.View;

internal sealed class ExpandMenuAction(ILocalizationService localizer, MainWindowViewModel window)
    : BuiltInMenuItem("skycd.expand", TextKeys.Expand, localizer)
{
    public override bool CanExecuteInMenu => window.CanExpandSelection("tree");
    public override string? Description => Localizer.Get("core.menu.commands.expand");
    public override object? Parameter => "tree";

    public override Task<bool> IsEnabledAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection) =>
        Task.FromResult(CanExecuteInMenu);

    public override Task ExecuteAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!CanExecuteInMenu) return Task.CompletedTask;

        Run("tree");
        return Task.CompletedTask;
    }
    internal void Run(string? pane)
    {
        if (window.TryResolveContextNode(pane, out var target))
        {
            target.IsExpanded = true;
            window.SelectedTreeNode = target;
            window.ShowTransientStatus(Localizer.Format(TextKeys.Expanded, target.Title));
        }
    }
}
