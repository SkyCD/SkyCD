using System.Collections.Generic;
using SkyCD.SDK.UI.Menu;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.Menus;

internal abstract class BuiltInMenuRoot(
    string commandId, string? titleKey = null, string? descriptionKey = null, int order = 0, string location = "")
    : IPositionedMenuItem
{
    public string CommandId => commandId;
    public string? Description => descriptionKey is null ? null : LocalizationService.Current.Get(descriptionKey);
    public string Location => location;
    public int Order => order;
    public abstract IReadOnlyCollection<IMenuItem> Submenus { get; }
    public string Title => titleKey is null ? string.Empty : LocalizationService.Current.Get(titleKey);
}
