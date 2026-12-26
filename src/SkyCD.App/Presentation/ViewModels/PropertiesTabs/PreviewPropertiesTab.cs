using SkyCD.Presentation.Localization;
using SkyCD.SDK.UI.Catalog.PropertiesTabs;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.ViewModels.PropertiesTabs;

internal sealed class PreviewPropertiesTab(PropertiesDialogViewModel dialog) : ICorePropertiesTab
{
    public string Key => "core.preview";
    public string Title => LocalizationService.Current.Get(AppPreviewKeys.PreviewPane);
    public int Order => 5;
    public bool IsVisible => dialog.Preview?.HasPreview == true;

    public ICatalogItemPropertiesTabInstance CreateTab() => new Instance(dialog);

    private sealed class Instance(PropertiesDialogViewModel dialog) : ICatalogItemPropertiesTabInstance
    {
        private object? content;
        public object Content => content ??= dialog.CreateCoreTabContent("PreviewTabContent");
    }
}
