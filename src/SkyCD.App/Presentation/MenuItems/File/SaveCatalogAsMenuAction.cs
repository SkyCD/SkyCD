using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.Database.Catalog.Items;
using SkyCD.Presentation.Localization;

namespace SkyCD.Presentation.MenuItems.File;

internal sealed class SaveCatalogAsMenuAction(MainWindowViewModel window)
    : BuiltInMenuItem("skycd.save-catalog-as", TextKeys.SaveAs)
{
    public override ICommand Command => window.SaveCatalogAsCommand;
    public override string? Key => "file_save_as";
    public override string? InputGesture => "F12";
    public override bool Enabled => window.IsSaveAsEnabled;

    public override Task<bool> IsEnabledAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection) =>
        Task.FromResult(Enabled && window.SaveCatalogAsCommand.CanExecute(null));

    public override Task ExecuteAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (Enabled && window.SaveCatalogAsCommand.CanExecute(null))
        {
            window.SaveCatalogAsCommand.Execute(null);
        }

        return Task.CompletedTask;
    }
}
