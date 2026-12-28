using System.Collections.Generic;
using SkyCD.SDK.UI.Menu;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.Menus;

internal abstract class BuiltInMainMenu(string commandId, string titleKey, string descriptionKey, int order)
    : IPositionedMenuItem
{
    public string CommandId => commandId;
    public string Description => LocalizationService.Current.Get(descriptionKey);
    public string Location => string.Empty;
    public int Order => order;
    public abstract IReadOnlyCollection<IMenuItem> Submenus { get; }
    public string Title => LocalizationService.Current.Get(titleKey);
}
