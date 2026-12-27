using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.Database.Catalog.Items;
using SkyCD.Presentation.Localization;

namespace SkyCD.Presentation.MenuItems.Edit;

internal sealed class RedoMenuAction(IAsyncRelayCommand command)
    : BuiltInMenuItem("skycd.redo", command, TextKeys.Redo)
{
    public override string? InputGesture => OperatingSystem.IsMacOS() ? "Meta+Shift+Z" : "Ctrl+Y";

    public override Task<bool> IsEnabledAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection) =>
        Task.FromResult(Enabled && Command.CanExecute(Parameter));

    public override Task ExecuteAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Enabled && command.CanExecute(Parameter) ? command.ExecuteAsync(Parameter) : Task.CompletedTask;
    }
}
