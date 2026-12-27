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

internal sealed class RedoMenuAction(MainWindowViewModel window)
    : BuiltInMenuItem("skycd.redo", TextKeys.Redo)
{
    public override ICommand Command => window.RedoCommand;
    public override string? InputGesture => OperatingSystem.IsMacOS() ? "Meta+Shift+Z" : "Ctrl+Y";

    public override Task<bool> IsEnabledAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection) =>
        Task.FromResult(window.RedoCommand.CanExecute(null));

    public override Task ExecuteAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return window.RedoCommand.CanExecute(null)
            ? window.RedoCommand.ExecuteAsync(null)
            : Task.CompletedTask;
    }
}
