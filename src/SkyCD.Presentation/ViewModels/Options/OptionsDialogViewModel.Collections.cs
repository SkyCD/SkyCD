using CommunityToolkit.Mvvm.ComponentModel;

namespace SkyCD.Presentation.ViewModels;

public partial class OptionsDialogViewModel
{
    public const string CollectionsCategoryId = "collections";

    [ObservableProperty]
    private CollectionsDialogViewModel? collectionsPage;

    public bool IsCollectionsCategorySelected => IsCategorySelected(CollectionsCategoryId);

    public bool ShowCollectionsSection =>
        IsCollectionsCategorySelected &&
        IsCurrentCategoryVisibleInSearch &&
        CollectionsPage is not null;

    public void SetCollections(CollectionsDialogViewModel page)
    {
        CollectionsPage = page;
        RefreshCategoriesPreservingSelection();
        NotifySettingsVisibilityChanged();
    }

    partial void OnCollectionsPageChanged(CollectionsDialogViewModel? value)
    {
        OnPropertyChanged(nameof(ShowCollectionsSection));
    }
}
