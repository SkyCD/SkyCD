using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.Database.Catalog.Items;
using SkyCD.Presentation.Localization;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.MenuItems.Edit;

internal sealed class CutMenuAction(ILocalizationService localizer, MainWindowViewModel window)
    : BuiltInMenuItem("skycd.cut", TextKeys.CutMenu, localizer)
{
    public override bool CanExecuteInMenu => window.IsCutEnabled;
    public override string? Description => Localizer.Get("core.menu.commands.cut");
    public override string? InputGesture => "Ctrl+X";

    public override Task<bool> IsEnabledAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection) =>
        Task.FromResult(CanExecuteInMenu);

    public override Task ExecuteAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!CanExecuteInMenu) return Task.CompletedTask;

        Run();
        return Task.CompletedTask;
    }
    internal void Run()
    {
        if (window.SelectedBrowserItem is { } selected)
        {
            window.ClipboardItem = selected;
            window.ShowTransientStatus(Localizer.Format(TextKeys.Cut, selected.Name));
        }
    }
}
