using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.Database.Catalog.Items;
using SkyCD.Presentation.Localization;

namespace SkyCD.Presentation.MenuItems.Edit;

internal sealed class CopyMenuAction(MainWindowViewModel window)
    : BuiltInMenuItem("skycd.copy", TextKeys.Copy)
{
    public override ICommand Command => window.CopyCommand;
    public override string? InputGesture => "Ctrl+C";
    public override object? Parameter => "tree";
    public override string? HotKey => null;

    public override Task<bool> IsEnabledAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection) =>
        Task.FromResult(window.CopyCommand.CanExecute("tree"));

    public override Task ExecuteAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (window.CopyCommand.CanExecute("tree"))
        {
            window.CopyCommand.Execute("tree");
        }

        return Task.CompletedTask;
    }
}
