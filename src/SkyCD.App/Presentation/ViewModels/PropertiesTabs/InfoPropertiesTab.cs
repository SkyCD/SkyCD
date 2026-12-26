using SkyCD.Presentation.Localization;
using SkyCD.SDK.UI.Catalog.PropertiesTabs;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.ViewModels.PropertiesTabs;

internal sealed class InfoPropertiesTab(PropertiesDialogViewModel dialog) : ICorePropertiesTab
{
    public string Key => "core.properties";
    public string Title => LocalizationService.Current.Get(AppUiKeys.Properties);
    public int Order => 1;
    public bool IsVisible => dialog.HasInfoTab;

    public ICatalogItemPropertiesTabInstance CreateTab() => new Instance(dialog);

    private sealed class Instance(PropertiesDialogViewModel dialog) : ICatalogItemPropertiesTabInstance
    {
        private object? content;
        public object Content => content ??= dialog.CreateCoreTabContent("InfoTabContent");
    }
}
