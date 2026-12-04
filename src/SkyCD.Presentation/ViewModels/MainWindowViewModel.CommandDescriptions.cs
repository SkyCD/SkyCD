using System.Windows.Input;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.ViewModels;

public partial class MainWindowViewModel
{
    public string DescribeCommand(ICommand command, string label, string? description = null)
    {
        if (!string.IsNullOrWhiteSpace(description))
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
            var candidate when ReferenceEquals(candidate, OpenCollectionsDialogCommand) => localization.Get("core.text.CommandHintCollections"),
            var candidate when ReferenceEquals(candidate, SaveCurrentSearchAsCollectionCommand) => localization.Get("core.text.CommandHintSaveSearch"),
            _ => label
        };
    }
}
