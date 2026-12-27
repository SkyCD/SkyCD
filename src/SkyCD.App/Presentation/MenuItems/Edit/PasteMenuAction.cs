using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.Database.Catalog.Items;
using SkyCD.Presentation.Localization;

namespace SkyCD.Presentation.MenuItems.Edit;

internal sealed class PasteMenuAction(MainWindowViewModel window)
    : BuiltInMenuItem("skycd.paste", TextKeys.Paste)
{
    public override ICommand Command => window.PasteCommand;
    public override string? InputGesture => "Ctrl+V";
    public override string? HotKey => null;

    public override Task<bool> IsEnabledAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection) =>
        Task.FromResult(window.PasteCommand.CanExecute(null));

    public override Task ExecuteAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (window.PasteCommand.CanExecute(null))
        {
            window.PasteCommand.Execute(null);
        }

        return Task.CompletedTask;
    }
}
