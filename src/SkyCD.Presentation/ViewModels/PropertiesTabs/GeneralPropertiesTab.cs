using System;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Presentation.Localization;
using SkyCD.SDK.UI.Catalog.PropertiesTabs;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.ViewModels.PropertiesTabs;

internal sealed class GeneralPropertiesTab(PropertiesDialogViewModel dialog) : ICorePropertiesTab
{
    public string Key => "core.general";
    public string Title => LocalizationService.Current.Get(AppUiKeys.General);
    public int Order => 0;
    public bool IsVisible => true;

    public ICatalogItemPropertiesTabInstance CreateTab() => new Instance(dialog);

    private sealed class Instance(PropertiesDialogViewModel dialog) : ICatalogItemPropertiesTabInstance
    {
        private object? content;
        private string appliedName = dialog.Name;
        private string appliedComments = dialog.Comments;
        private float appliedRating = dialog.Rating;

        public object Content => content ??= dialog.CreateCoreTabContent("GeneralTabContent");
        private bool NameChanged => !string.Equals(dialog.Name, appliedName, StringComparison.Ordinal);
        private bool CommentsChanged => !string.Equals(dialog.Comments, appliedComments, StringComparison.Ordinal);
        private bool RatingChanged => dialog.Rating != appliedRating;
        public bool IsChanged => dialog.CatalogEdit is not null && (RatingChanged || NameChanged || CommentsChanged);

        public Task CommitAsync(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            dialog.CatalogEdit?.CommitGeneral(NameChanged, CommentsChanged, RatingChanged);
            appliedName = dialog.Name;
            appliedComments = dialog.Comments;
            appliedRating = dialog.Rating;
            return Task.CompletedTask;
        }
    }
}
