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
            var candidate when ReferenceEquals(candidate, NewCatalogCommand) => localization.Get("core.menu.commands.new_catalog"),
            var candidate when ReferenceEquals(candidate, OpenCatalogCommand) => localization.Get("core.menu.commands.open_catalog"),
            var candidate when ReferenceEquals(candidate, SaveCatalogCommand) => localization.Get("core.menu.commands.save_catalog"),
            var candidate when ReferenceEquals(candidate, SaveCatalogAsCommand) => localization.Get("core.menu.commands.save_catalog_as"),
            var candidate when ReferenceEquals(candidate, ExportCatalogCommand) => localization.Get("core.menu.commands.export_catalog"),
            var candidate when ReferenceEquals(candidate, UndoCommand) => localization.Get("core.menu.commands.undo"),
            var candidate when ReferenceEquals(candidate, RedoCommand) => localization.Get("core.menu.commands.redo"),
            var candidate when ReferenceEquals(candidate, AddItemCommand) => localization.Get("core.menu.commands.add_item"),
            var candidate when ReferenceEquals(candidate, DeleteItemCommand) => localization.Get("core.menu.commands.delete_item"),
            var candidate when ReferenceEquals(candidate, OpenPropertiesCommand) => localization.Get("core.menu.commands.properties"),
            var candidate when ReferenceEquals(candidate, SetViewModeCommand) => localization.Format("core.menu.commands.view_mode", label),
            var candidate when ReferenceEquals(candidate, ToggleStatusBarCommand) => localization.Get("core.menu.commands.status_bar"),
            var candidate when ReferenceEquals(candidate, RefreshCommand) => localization.Get("core.menu.commands.refresh"),
            var candidate when ReferenceEquals(candidate, FindCatalogCommand) => localization.Get("core.menu.commands.find"),
            var candidate when ReferenceEquals(candidate, ToggleQuickFilterCommand) => localization.Get("core.menu.commands.find"),
            var candidate when ReferenceEquals(candidate, AdvancedFindCatalogCommand) => localization.Get("core.menu.commands.advanced_find"),
            var candidate when ReferenceEquals(candidate, OpenOptionsCommand) => localization.Get("core.menu.commands.options"),
            var candidate when ReferenceEquals(candidate, OpenTagsDialogCommand) => localization.Get("core.menu.commands.tags"),
            var candidate when ReferenceEquals(candidate, OpenCollectionsDialogCommand) && parameter is string =>
                localization.Format("core.menu.commands.open_collection", label),
            var candidate when ReferenceEquals(candidate, OpenCollectionsDialogCommand) => localization.Get("core.menu.commands.collections"),
            var candidate when ReferenceEquals(candidate, SaveCurrentSearchAsCollectionCommand) => localization.Get("core.menu.commands.save_search"),
            var candidate when ReferenceEquals(candidate, ExitApplicationCommand) => localization.Get("core.menu.commands.exit"),
            var candidate when ReferenceEquals(candidate, RenameItemCommand) => localization.Get("core.menu.commands.rename"),
            var candidate when ReferenceEquals(candidate, CopyCommand) => localization.Get("core.menu.commands.copy"),
            var candidate when ReferenceEquals(candidate, CutCommand) => localization.Get("core.menu.commands.cut"),
            var candidate when ReferenceEquals(candidate, PasteCommand) => localization.Get("core.menu.commands.paste"),
            var candidate when ReferenceEquals(candidate, ExpandSelectionCommand) => localization.Get("core.menu.commands.expand"),
            var candidate when ReferenceEquals(candidate, CollapseSelectionCommand) => localization.Get("core.menu.commands.collapse"),
            var candidate when ReferenceEquals(candidate, OpenProjectWebsiteCommand) => localization.Get("core.menu.commands.source_forge"),
            var candidate when ReferenceEquals(candidate, OpenGithubAreaCommand) => localization.Get("core.menu.commands.git_hub"),
            var candidate when ReferenceEquals(candidate, OpenAboutCommand) => localization.Get("core.menu.commands.about"),
            var candidate when ReferenceEquals(candidate, FillMissingDataCommand) => localization.Get("core.menu.commands.fill_missing_data"),
            var candidate when ReferenceEquals(candidate, OpenDetailsColumnsOptionsCommand) => localization.Get("core.menu.commands.column_options"),
            var candidate when ReferenceEquals(candidate, ToggleCapturePausedCommand) => localization.Get("core.menu.commands.capture_pause"),
            var candidate when ReferenceEquals(candidate, ToggleInternetSourceRefreshCommand) => localization.Get("core.menu.commands.internet_source_refresh"),
            var candidate when ReferenceEquals(candidate, RefreshInternetSourceCommand) => localization.Get("core.menu.commands.internet_source_sync"),
            var candidate when ReferenceEquals(candidate, CreateCollectionCommand) => localization.Get("core.menu.commands.new_collection"),
            var candidate when ReferenceEquals(candidate, ToggleDetailsColumnCommand) &&
                               DetailsColumnsCatalog.Find(parameter as string)?.IsRequired == true =>
                localization.Format("core.menu.commands.required_column", label),
            var candidate when ReferenceEquals(candidate, ToggleDetailsColumnCommand) => localization.Format("core.menu.commands.column_visibility", label),
            var candidate when ReferenceEquals(candidate, ToggleTagForEntriesCommand) => localization.Format("core.menu.commands.toggle_tag", label),
            var candidate when ReferenceEquals(candidate, ToggleCollectionForEntriesCommand) => localization.Format("core.menu.commands.toggle_collection", label),
            var candidate when ReferenceEquals(candidate, ApplyBrowserItemStatusCommand) && parameter is string statusName =>
                localization.Format("core.menu.commands.apply_status", statusName),
            var candidate when ReferenceEquals(candidate, ApplyBrowserItemStatusCommand) =>
                localization.Get("core.menu.commands.clear_status"),
            var candidate when ReferenceEquals(candidate, SetSortModeCommand) =>
                DescribeSortCriterion(parameter, label),
            _ => localization.Format("core.menu.commands.plugin_command", label)
        };
    }

    private static string DescribeSortCriterion(object? criterion, string label)
    {
        var localization = LocalizationService.Current;
        return criterion switch
        {
            DetailsColumnsCatalog.NameId => localization.Get("core.menu.commands.sort_name"),
            DetailsColumnsCatalog.SizeId => localization.Get("core.menu.commands.sort_size"),
            DetailsColumnsCatalog.TypeId => localization.Get("core.menu.commands.sort_type"),
            DetailsColumnsCatalog.StatusId => localization.Get("core.menu.commands.sort_status"),
            _ => localization.Format("core.menu.commands.sort_column", label)
        };
    }
}
