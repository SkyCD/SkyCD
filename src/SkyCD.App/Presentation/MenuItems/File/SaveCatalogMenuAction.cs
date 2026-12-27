using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.Database.Catalog.Items;
using SkyCD.Presentation.Localization;

namespace SkyCD.Presentation.MenuItems.File;

internal sealed class SaveCatalogMenuAction(ICommand command)
    : BuiltInMenuItem("skycd.save-catalog", command, TextKeys.Save)
{
    public override string? InputGesture => "Ctrl+S";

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
