using SkyCD.SDK.Capabilities.Catalog;

namespace SkyCD.Presentation.ViewModels.PropertiesTabs;

/// <summary>Built-in tab metadata whose visibility follows the current dialog state.</summary>
internal interface ICorePropertiesTab : ICatalogItemPropertiesTab
{
    bool IsVisible { get; }
}
