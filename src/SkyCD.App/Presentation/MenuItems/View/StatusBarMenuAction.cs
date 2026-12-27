using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.Database.Catalog.Items;
using SkyCD.Presentation.Localization;

namespace SkyCD.Presentation.MenuItems.View;

internal sealed class StatusBarMenuAction(ICommand command, bool isChecked)
    : BuiltInMenuItem("skycd.status-bar", command, TextKeys.StatusBar)
{
    public override string? Key => "statusbar";
    public override object? DisplayIcon => isChecked ? '✓' : '\u00A0';

    public override Task<bool> IsEnabledAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection) =>
        Task.FromResult(Enabled && Command.CanExecute(Parameter));

    public override Task ExecuteAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (Enabled && Command.CanExecute(Parameter)) Command.Execute(Parameter);
        return Task.CompletedTask;
    }
}
