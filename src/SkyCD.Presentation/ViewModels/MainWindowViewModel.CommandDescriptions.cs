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
            var candidate when ReferenceEquals(candidate, NewCatalogCommand) => localization.Get("core.text.CommandHintNewCatalog"),
            var candidate when ReferenceEquals(candidate, OpenCatalogCommand) => localization.Get("core.text.CommandHintOpenCatalog"),
            var candidate when ReferenceEquals(candidate, SaveCatalogCommand) => localization.Get("core.text.CommandHintSaveCatalog"),
            var candidate when ReferenceEquals(candidate, SaveCatalogAsCommand) => localization.Get("core.text.CommandHintSaveCatalogAs"),
            var candidate when ReferenceEquals(candidate, ExportCatalogCommand) => localization.Get("core.text.CommandHintExportCatalog"),
            var candidate when ReferenceEquals(candidate, UndoCommand) => localization.Get("core.text.CommandHintUndo"),
            var candidate when ReferenceEquals(candidate, RedoCommand) => localization.Get("core.text.CommandHintRedo"),
            var candidate when ReferenceEquals(candidate, AddItemCommand) => localization.Get("core.text.CommandHintAddItem"),
            var candidate when ReferenceEquals(candidate, DeleteItemCommand) => localization.Get("core.text.CommandHintDeleteItem"),
            var candidate when ReferenceEquals(candidate, OpenPropertiesCommand) => localization.Get("core.text.CommandHintProperties"),
            var candidate when ReferenceEquals(candidate, SetViewModeCommand) => localization.Format("core.text.CommandHintViewMode", label),
            var candidate when ReferenceEquals(candidate, ToggleStatusBarCommand) => localization.Get("core.text.CommandHintStatusBar"),
            var candidate when ReferenceEquals(candidate, RefreshCommand) => localization.Get("core.text.CommandHintRefresh"),
            var candidate when ReferenceEquals(candidate, FindCatalogCommand) => localization.Get("core.text.CommandHintFind"),
            var candidate when ReferenceEquals(candidate, ToggleQuickFilterCommand) => localization.Get("core.text.CommandHintFind"),
            var candidate when ReferenceEquals(candidate, AdvancedFindCatalogCommand) => localization.Get("core.text.CommandHintAdvancedFind"),
            var candidate when ReferenceEquals(candidate, OpenOptionsCommand) => localization.Get("core.text.CommandHintOptions"),
            var candidate when ReferenceEquals(candidate, OpenTagsDialogCommand) => localization.Get("core.text.CommandHintTags"),
            var candidate when ReferenceEquals(candidate, OpenCollectionsDialogCommand) && parameter is string =>
                localization.Format("core.text.CommandHintOpenCollection", label),
            var candidate when ReferenceEquals(candidate, OpenCollectionsDialogCommand) => localization.Get("core.text.CommandHintCollections"),
            var candidate when ReferenceEquals(candidate, SaveCurrentSearchAsCollectionCommand) => localization.Get("core.text.CommandHintSaveSearch"),
            var candidate when ReferenceEquals(candidate, ExitApplicationCommand) => localization.Get("core.text.CommandHintExit"),
            var candidate when ReferenceEquals(candidate, RenameItemCommand) => localization.Get("core.text.CommandHintRename"),
            var candidate when ReferenceEquals(candidate, CopyCommand) => localization.Get("core.text.CommandHintCopy"),
            var candidate when ReferenceEquals(candidate, CutCommand) => localization.Get("core.text.CommandHintCut"),
            var candidate when ReferenceEquals(candidate, PasteCommand) => localization.Get("core.text.CommandHintPaste"),
            var candidate when ReferenceEquals(candidate, ExpandSelectionCommand) => localization.Get("core.text.CommandHintExpand"),
            var candidate when ReferenceEquals(candidate, CollapseSelectionCommand) => localization.Get("core.text.CommandHintCollapse"),
            var candidate when ReferenceEquals(candidate, OpenProjectWebsiteCommand) => localization.Get("core.text.CommandHintSourceForge"),
            var candidate when ReferenceEquals(candidate, OpenGithubAreaCommand) => localization.Get("core.text.CommandHintGitHub"),
            var candidate when ReferenceEquals(candidate, OpenAboutCommand) => localization.Get("core.text.CommandHintAbout"),
            var candidate when ReferenceEquals(candidate, FillMissingDataCommand) => localization.Get("core.text.CommandHintFillMissingData"),
            var candidate when ReferenceEquals(candidate, OpenDetailsColumnsOptionsCommand) => localization.Get("core.text.CommandHintColumnOptions"),
            var candidate when ReferenceEquals(candidate, ToggleCapturePausedCommand) => localization.Get("core.text.CommandHintCapturePause"),
            var candidate when ReferenceEquals(candidate, ToggleInternetSourceRefreshCommand) => localization.Get("core.text.CommandHintInternetSourceRefresh"),
            var candidate when ReferenceEquals(candidate, RefreshInternetSourceCommand) => localization.Get("core.text.CommandHintInternetSourceSync"),
            var candidate when ReferenceEquals(candidate, CreateCollectionCommand) => localization.Get("core.text.CommandHintNewCollection"),
            var candidate when ReferenceEquals(candidate, ToggleDetailsColumnCommand) &&
                               DetailsColumnsCatalog.Find(parameter as string)?.IsRequired == true =>
                localization.Format("core.text.CommandHintRequiredColumn", label),
            var candidate when ReferenceEquals(candidate, ToggleDetailsColumnCommand) => localization.Format("core.text.CommandHintColumnVisibility", label),
            var candidate when ReferenceEquals(candidate, ToggleTagForEntriesCommand) => localization.Format("core.text.CommandHintToggleTag", label),
            var candidate when ReferenceEquals(candidate, ToggleCollectionForEntriesCommand) => localization.Format("core.text.CommandHintToggleCollection", label),
            var candidate when ReferenceEquals(candidate, ApplyBrowserItemStatusCommand) && parameter is string statusName =>
                localization.Format("core.text.CommandHintApplyStatus", statusName),
            var candidate when ReferenceEquals(candidate, ApplyBrowserItemStatusCommand) =>
                localization.Get("core.text.CommandHintClearStatus"),
            var candidate when ReferenceEquals(candidate, SetSortModeCommand) =>
                DescribeSortCriterion(parameter, label),
            _ => localization.Format("core.text.CommandHintPluginCommand", label)
        };
    }

    private static string DescribeSortCriterion(object? criterion, string label)
    {
        var localization = LocalizationService.Current;
        return criterion switch
        {
            DetailsColumnsCatalog.NameId => localization.Get("core.text.CommandHintSortName"),
            DetailsColumnsCatalog.SizeId => localization.Get("core.text.CommandHintSortSize"),
            DetailsColumnsCatalog.TypeId => localization.Get("core.text.CommandHintSortType"),
            DetailsColumnsCatalog.StatusId => localization.Get("core.text.CommandHintSortStatus"),
            _ => localization.Format("core.text.CommandHintSortColumn", label)
        };
    }
}
