using System;
using System.Windows.Input;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.ViewModels;

public partial class MainWindowViewModel
{
    public string DescribeCommand(ICommand command, string label, string? description = null, object? parameter = null)
    {
        if (!string.IsNullOrWhiteSpace(description)
            && !string.Equals(description.Trim(), label.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return description;
        }

        var localization = LocalizationService.Current;
        return command switch
        {
            var candidate when ReferenceEquals(candidate, NewCatalogCommand) => localization.Get("core.menu.commands.newCatalog"),
            var candidate when ReferenceEquals(candidate, OpenCatalogCommand) => localization.Get("core.menu.commands.openCatalog"),
            var candidate when ReferenceEquals(candidate, SaveCatalogCommand) => localization.Get("core.menu.commands.saveCatalog"),
            var candidate when ReferenceEquals(candidate, SaveCatalogAsCommand) => localization.Get("core.menu.commands.saveCatalogAs"),
            var candidate when ReferenceEquals(candidate, ExportCatalogCommand) => localization.Get("core.menu.commands.exportCatalog"),
            var candidate when ReferenceEquals(candidate, UndoCommand) => localization.Get("core.menu.commands.undo"),
            var candidate when ReferenceEquals(candidate, RedoCommand) => localization.Get("core.menu.commands.redo"),
            var candidate when ReferenceEquals(candidate, AddItemCommand) => localization.Get("core.menu.commands.addItem"),
            var candidate when ReferenceEquals(candidate, DeleteItemCommand) => localization.Get("core.menu.commands.deleteItem"),
            var candidate when ReferenceEquals(candidate, OpenPropertiesCommand) => localization.Get("core.menu.commands.properties"),
            var candidate when ReferenceEquals(candidate, SetViewModeCommand) => localization.Format("core.menu.commands.viewMode", label),
            var candidate when ReferenceEquals(candidate, ToggleStatusBarCommand) => localization.Get("core.menu.commands.statusBar"),
            var candidate when ReferenceEquals(candidate, RefreshCommand) => localization.Get("core.menu.commands.refresh"),
            var candidate when ReferenceEquals(candidate, FindCatalogCommand) => localization.Get("core.menu.commands.find"),
            var candidate when ReferenceEquals(candidate, ToggleQuickFilterCommand) => localization.Get("core.menu.commands.find"),
            var candidate when ReferenceEquals(candidate, AdvancedFindCatalogCommand) => localization.Get("core.menu.commands.advancedFind"),
            var candidate when ReferenceEquals(candidate, OpenOptionsCommand) => localization.Get("core.menu.commands.options"),
            var candidate when ReferenceEquals(candidate, OpenTagsDialogCommand) => localization.Get("core.menu.commands.tags"),
            var candidate when ReferenceEquals(candidate, OpenCollectionsDialogCommand) && parameter is string =>
                localization.Format("core.menu.commands.openCollection", label),
            var candidate when ReferenceEquals(candidate, OpenCollectionsDialogCommand) => localization.Get("core.menu.commands.collections"),
            var candidate when ReferenceEquals(candidate, SaveCurrentSearchAsCollectionCommand) => localization.Get("core.menu.commands.saveSearch"),
            var candidate when ReferenceEquals(candidate, ExitApplicationCommand) => localization.Get("core.menu.commands.exit"),
            var candidate when ReferenceEquals(candidate, RenameItemCommand) => localization.Get("core.menu.commands.rename"),
            var candidate when ReferenceEquals(candidate, CopyCommand) => localization.Get("core.menu.commands.copy"),
            var candidate when ReferenceEquals(candidate, CutCommand) => localization.Get("core.menu.commands.cut"),
            var candidate when ReferenceEquals(candidate, PasteCommand) => localization.Get("core.menu.commands.paste"),
            var candidate when ReferenceEquals(candidate, ExpandSelectionCommand) => localization.Get("core.menu.commands.expand"),
            var candidate when ReferenceEquals(candidate, CollapseSelectionCommand) => localization.Get("core.menu.commands.collapse"),
            var candidate when ReferenceEquals(candidate, OpenProjectWebsiteCommand) => localization.Get("core.menu.commands.sourceForge"),
            var candidate when ReferenceEquals(candidate, OpenGithubAreaCommand) => localization.Get("core.menu.commands.gitHub"),
            var candidate when ReferenceEquals(candidate, OpenAboutCommand) => localization.Get("core.menu.commands.about"),
            var candidate when ReferenceEquals(candidate, FillMissingDataCommand) => localization.Get("core.menu.commands.fillMissingData"),
            var candidate when ReferenceEquals(candidate, OpenDetailsColumnsOptionsCommand) => localization.Get("core.menu.commands.columnOptions"),
            var candidate when ReferenceEquals(candidate, ToggleCapturePausedCommand) => localization.Get("core.menu.commands.capturePause"),
            var candidate when ReferenceEquals(candidate, ToggleInternetSourceRefreshCommand) => localization.Get("core.menu.commands.internetSourceRefresh"),
            var candidate when ReferenceEquals(candidate, RefreshInternetSourceCommand) => localization.Get("core.menu.commands.internetSourceSync"),
            var candidate when ReferenceEquals(candidate, CreateCollectionCommand) => localization.Get("core.menu.commands.newCollection"),
            var candidate when ReferenceEquals(candidate, ToggleDetailsColumnCommand) &&
                               DetailsColumnsCatalog.Find(parameter as string)?.IsRequired == true =>
                localization.Format("core.menu.commands.requiredColumn", label),
            var candidate when ReferenceEquals(candidate, ToggleDetailsColumnCommand) => localization.Format("core.menu.commands.columnVisibility", label),
            var candidate when ReferenceEquals(candidate, ToggleTagForEntriesCommand) => localization.Format("core.menu.commands.toggleTag", label),
            var candidate when ReferenceEquals(candidate, ToggleCollectionForEntriesCommand) => localization.Format("core.menu.commands.toggleCollection", label),
            var candidate when ReferenceEquals(candidate, ApplyBrowserItemStatusCommand) && parameter is string statusName =>
                localization.Format("core.menu.commands.applyStatus", statusName),
            var candidate when ReferenceEquals(candidate, ApplyBrowserItemStatusCommand) =>
                localization.Get("core.menu.commands.clearStatus"),
            var candidate when ReferenceEquals(candidate, SetSortModeCommand) =>
                DescribeSortCriterion(parameter, label),
            _ => localization.Format("core.menu.commands.pluginCommand", label)
        };
    }

    private static string DescribeSortCriterion(object? criterion, string label)
    {
        var localization = LocalizationService.Current;
        return criterion switch
        {
            DetailsColumnsCatalog.NameId => localization.Get("core.menu.commands.sortName"),
            DetailsColumnsCatalog.SizeId => localization.Get("core.menu.commands.sortSize"),
            DetailsColumnsCatalog.TypeId => localization.Get("core.menu.commands.sortType"),
            DetailsColumnsCatalog.StatusId => localization.Get("core.menu.commands.sortStatus"),
            _ => localization.Format("core.menu.commands.sortColumn", label)
        };
    }
}
