using SkyCD.Presentation.Menus;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.UserInterfaceCommands;

internal abstract class BuiltInMenuAndToolbarCommand(
    string commandId, string titleKey, string location, ILocalizationService localizer, byte[] artwork)
    : BuiltInMenuItem(commandId, titleKey, location, localizer)
{
    public override byte[] Icon => artwork;
}
