using System.Threading;
using System.Threading.Tasks;
using SkyCD.Presentation.Localization;
using SkyCD.SDK.UI.Catalog.PropertiesTabs;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.ViewModels.PropertiesTabs;

internal sealed class SourceRefreshPropertiesTab(PropertiesDialogViewModel dialog) : ICorePropertiesTab
{
    public string Key => "core.source_refresh";
    public string Title => LocalizationService.Current.Get(AppUiKeys.SourceRefresh);
    public int Order => 4;
    public bool IsVisible => dialog.HasInternetSourceSettings;

    public ICatalogItemPropertiesTabInstance CreateTab() => new Instance(dialog);

    private sealed class Instance(PropertiesDialogViewModel dialog) : ICatalogItemPropertiesTabInstance
    {
        private object? content;
        private decimal? appliedMinutes;
        public object Content => content ??= dialog.CreateCoreTabContent("SourceRefreshTabContent");
        public bool IsChanged => dialog.CatalogEdit is not null && dialog.HasInternetSourceSettings &&
            dialog.InternetSourceSyncMinutes != (appliedMinutes ?? dialog.InitialInternetSourceSyncMinutes);

        public Task CommitAsync(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            dialog.CatalogEdit?.CommitSourceRefresh();
            appliedMinutes = dialog.InternetSourceSyncMinutes;
            return Task.CompletedTask;
        }
    }
}
