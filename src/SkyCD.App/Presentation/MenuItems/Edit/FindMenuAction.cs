using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.Database.Catalog.Items;
using SkyCD.Presentation.Localization;

namespace SkyCD.Presentation.MenuItems.Edit;

internal sealed class FindMenuAction(MainWindowViewModel window)
    : BuiltInMenuItem("skycd.find", TextKeys.Find)
{
    public override ICommand Command => window.FindCatalogCommand;
    public override string? Key => "edit_find";
    public override string? InputGesture => "Ctrl+F";
    public override object? DisplayIcon => window.IsQuickFilterOpen ? '✓' : '\u00A0';

    public override Task<bool> IsEnabledAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection) =>
        Task.FromResult(window.FindCatalogCommand.CanExecute(null));

    public override Task ExecuteAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (window.FindCatalogCommand.CanExecute(null))
        {
            window.FindCatalogCommand.Execute(null);
        }

        return Task.CompletedTask;
    }
}
