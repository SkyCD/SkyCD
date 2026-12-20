using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Presentation.Localization;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.ViewModels.PropertiesTabs;

internal sealed class TagsPropertiesTab(PropertiesDialogViewModel dialog) : ICorePropertiesTab
{
    public string Key => "core.tags";
    public string Title => LocalizationService.Current.Get(AppUiKeys.Tags);
    public int Order => 2;
    public bool IsVisible => dialog.HasTagsTab;

    public ICatalogItemPropertiesTabInstance CreateTab() => new Instance(dialog);

    private sealed class Instance(PropertiesDialogViewModel dialog) : ICatalogItemPropertiesTabInstance
    {
        private object? content;
        private IReadOnlyList<string>? appliedTags;
        public object Content => content ??= dialog.CreateCoreTabContent("TagsTabContent");
        public bool IsChanged => dialog.CatalogEdit is not null && dialog.HasTagsTab &&
            !dialog.GetAssignedTagIds().SequenceEqual(appliedTags ?? dialog.InitialAssignedTagIds, StringComparer.Ordinal);

        public Task CommitAsync(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            dialog.CatalogEdit?.CommitTags();
            appliedTags = dialog.GetAssignedTagIds();
            return Task.CompletedTask;
        }
    }
}
