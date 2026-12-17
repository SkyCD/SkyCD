using System.Linq;
using Avalonia.Controls;
using SkyCD.Documents;
using SkyCD.Database.CouchbaseLite.Repository;
using SkyCD.Documents.Enum;
using SkyCD.Documents.Repository;
using SkyCD.Presentation.ViewModels;

namespace SkyCD.App.Views;

internal sealed class MainWindowSessionState(AppOptionsDocumentRepository repository,
    IRepository<CatalogWorkingStateDocument> catalogWorkingState)
{
    public void Save(Window window, ColumnDefinition treePaneColumn, MainWindowViewModel vm)
    {
        var options = repository.GetOrCreateAppOptions();

        MainWindowPlacement.Capture(options.Window, window.WindowState, window.Position,
            window.Width, window.Height, treePaneColumn.Width);

        options.IsStatusBarVisible = vm.IsStatusBarVisible;
        options.Browser.ViewMode = (SavedBrowserViewMode)vm.CurrentViewMode;
        options.Browser.SortMode = vm.CurrentSortMode;
        options.Browser.SortDescending = vm.IsSortDescending;
        options.Browser.DetailsColumns = vm.GetDetailsColumnSettings().ToList();
        repository.Save(AppOptionsDocument.DocumentId, options);
        SaveCatalogPath(vm.CurrentCatalogPath);
    }

    public void SaveCatalogPath(string? path) => catalogWorkingState.Save(CatalogWorkingStateDocument.DocumentId,
        new CatalogWorkingStateDocument { LastOpenedCatalogPath = path });
}
