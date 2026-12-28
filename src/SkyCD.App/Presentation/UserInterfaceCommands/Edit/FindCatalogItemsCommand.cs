using SkyCD.Presentation.Icons;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.Database.Catalog.Items;
using SkyCD.Presentation.Localization;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.UserInterfaceCommands.Edit;

internal sealed class FindCatalogItemsCommand(ILocalizationService localizer, MainWindowViewModel catalogViewModel)
    : BuiltInMenuAndToolbarCommand(ToolbarCommandIds.Find, TextKeys.Find, "Edit", localizer,
        AppUiKeys.ToolsMenu, BuiltInToolbarArtwork.Find)
{
    internal event EventHandler? Requested;

    public override string? Description => Localizer.Get("core.menu.commands.find");
    public override object? DisplayIcon => catalogViewModel.IsQuickFilterOpen ? '✓' : '\u00A0';
    public override string? InputGesture => "Ctrl+F";
    public override string? Key => "edit_find";

    protected override bool ToolbarChecked => catalogViewModel.IsQuickFilterOpen;
    protected override bool ToolbarToggle => true;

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

    protected override Task ExecuteFromToolbarAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (catalogViewModel.IsQuickFilterOpen)
        {
            catalogViewModel.CloseQuickFilter();
            return Task.CompletedTask;
        }

        return ExecuteAsync(catalog, selection, cancellationToken);
    }
}
