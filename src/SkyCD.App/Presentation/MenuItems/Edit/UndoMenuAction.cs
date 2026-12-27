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

internal sealed class UndoMenuAction(MainWindowViewModel window)
    : BuiltInMenuItem("skycd.undo", TextKeys.Undo)
{
    public override bool CanExecuteInMenu => window.CanUndo;
    public override string? Description => LocalizationService.Current.Get("core.menu.commands.undo");
    public override string? InputGesture => OperatingSystem.IsMacOS() ? "Meta+Z" : "Ctrl+Z";

    public override Task<bool> IsEnabledAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection) =>
        Task.FromResult(CanExecuteInMenu);

    public override Task ExecuteAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!CanExecuteInMenu) return Task.CompletedTask;

        return window.Undo();
    }
}
