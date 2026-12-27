using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.Database.Catalog.Items;
using SkyCD.Presentation.Localization;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.MenuItems.Edit;

internal sealed class FindMenuAction(ILocalizationService localizer, MainWindowViewModel catalogViewModel)
    : BuiltInMenuItem("skycd.find", TextKeys.Find, localizer)
{
    internal event EventHandler? Requested;

    public override string? Description => Localizer.Get("core.menu.commands.find");
    public override object? DisplayIcon => catalogViewModel.IsQuickFilterOpen ? '✓' : '\u00A0';
    public override string? InputGesture => "Ctrl+F";
    public override string? Key => "edit_find";

    public override Task ExecuteAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        catalogViewModel.IsQuickFilterOpen = true;
        Requested?.Invoke(catalogViewModel, EventArgs.Empty);
        return Task.CompletedTask;
    }

    public override Task<bool> IsEnabledAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection) =>
        Task.FromResult(CanExecuteInMenu);
}
