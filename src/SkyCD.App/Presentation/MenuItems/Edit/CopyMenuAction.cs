using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.Database.Catalog.Items;
using SkyCD.Presentation.Localization;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.MenuItems.Edit;

internal sealed class CopyMenuAction(ILocalizationService localizer, MainWindowViewModel window)
    : BuiltInMenuItem("skycd.copy", TextKeys.Copy, localizer)
{
    public override bool CanExecuteInMenu => window.CanCopy("tree");
    public override string? Description => Localizer.Get("core.menu.commands.copy");
    public override string? InputGesture => "Ctrl+C";
    public override object? Parameter => "tree";
    public override string? HotKey => null;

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
    internal void Run(object? targetPane)
    {
        if (window.GetCopyTarget(targetPane) is { } target)
        {
            window.ClipboardItem = target;
            window.ShowTransientStatus(Localizer.Format(TextKeys.Copied, target.Name));
        }
    }
}
