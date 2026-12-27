using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.Database.Catalog.Items;
using SkyCD.Presentation.Localization;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.MenuItems.Edit;

internal sealed class PasteMenuAction(ILocalizationService localizer, MainWindowViewModel window)
    : BuiltInMenuItem("skycd.paste", TextKeys.Paste, localizer)
{
    public override bool CanExecuteInMenu => window.IsPasteEnabled;
    public override string? Description => Localizer.Get("core.menu.commands.paste");
    public override string? InputGesture => "Ctrl+V";
    public override string? HotKey => null;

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
        if (window.ClipboardItem is not null)
        {
            window.StatusText = Localizer.Get(TextKeys.PasteUnavailable);
        }
    }
}
