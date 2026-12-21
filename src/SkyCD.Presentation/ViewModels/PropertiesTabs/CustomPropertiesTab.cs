using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Presentation.Localization;
using SkyCD.SDK.UI.Catalog.PropertiesTabs;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.ViewModels.PropertiesTabs;

internal sealed class CustomPropertiesTab(PropertiesDialogViewModel dialog) : ICorePropertiesTab
{
    public string Key => "core.custom";
    public string Title => LocalizationService.Current.Get(AppUiKeys.CustomProperties);
    public int Order => 3;
    public bool IsVisible => dialog.HasCustomProperties;

    public ICatalogItemPropertiesTabInstance CreateTab() => new Instance(dialog);

    private sealed class Instance(PropertiesDialogViewModel dialog) : ICatalogItemPropertiesTabInstance
    {
        private object? content;
        private Dictionary<string, string?>? appliedValues;
        public object Content => content ??= dialog.CreateCoreTabContent("CustomPropertiesTabContent");
        public bool IsChanged => dialog.CatalogEdit is not null && dialog.CustomProperties.Any(HasChange);

        private bool HasChange(CustomPropertyItemViewModel property)
        {
            if (dialog.IsRatingProperty(property.Name.Trim())) return false;
            if (appliedValues?.TryGetValue(property.Name, out var previous) == true)
                return property.DefaultValue != previous;
            return dialog.HasOriginalCustomPropertyChange(property);
        }

        public Task CommitAsync(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var changes = dialog.CustomProperties.Where(HasChange)
                .ToDictionary(property => property.Name, property => (string?)property.DefaultValue, StringComparer.Ordinal);
            dialog.CatalogEdit?.CommitCustomProperties(changes);
            appliedValues = dialog.CustomProperties.ToDictionary(property => property.Name, property => (string?)property.DefaultValue, StringComparer.Ordinal);
            return Task.CompletedTask;
        }
    }
}
