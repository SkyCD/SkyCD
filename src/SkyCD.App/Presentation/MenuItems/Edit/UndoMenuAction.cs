using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.Database.Catalog.Items;
using SkyCD.Presentation.Localization;

namespace SkyCD.Presentation.MenuItems.Edit;

internal sealed class UndoMenuAction(MainWindowViewModel window)
    : BuiltInMenuItem("skycd.undo", TextKeys.Undo)
{
    public override ICommand Command => window.UndoCommand;
    public override string? InputGesture => OperatingSystem.IsMacOS() ? "Meta+Z" : "Ctrl+Z";

    public override Task<bool> IsEnabledAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection) =>
        Task.FromResult(window.UndoCommand.CanExecute(null));

    public override Task ExecuteAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return window.UndoCommand.CanExecute(null)
            ? window.UndoCommand.ExecuteAsync(null)
            : Task.CompletedTask;
    }
}
