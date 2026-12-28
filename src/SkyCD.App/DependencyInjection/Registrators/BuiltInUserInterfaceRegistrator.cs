using System.Linq;
using DryIoc;
using SkyCD.Presentation.MenuItems;
using SkyCD.Presentation.Menus;
using SkyCD.Presentation.Toolbars;
using SkyCD.SDK.UI.Menu;

namespace SkyCD.App.DependencyInjection.Registrators;

internal static class BuiltInUserInterfaceRegistrator
{
    internal static void RegisterServices(IRegistrator registrator)
    {
        var menuItemContract = typeof(IBuiltInMenuItem);
        var toolbarButtonContract = typeof(IBuiltInToolbarButton);
        var positionedMenuContract = typeof(IPositionedMenuItem);
        foreach (var item in menuItemContract.Assembly.GetTypes().Where(type => type.IsClass && !type.IsAbstract))
        {
            var isToolbarButton = toolbarButtonContract.IsAssignableFrom(item);
            var isTopLevelMenu = typeof(BuiltInMainMenu).IsAssignableFrom(item);
            if (!isToolbarButton && !isTopLevelMenu && !menuItemContract.IsAssignableFrom(item)
                && !typeof(ICatalogContextMenu).IsAssignableFrom(item) && !typeof(IBuiltInToolbar).IsAssignableFrom(item))
            {
                continue;
            }

            var reuse = typeof(IContextualMenuItem).IsAssignableFrom(item) ? Reuse.Transient : Reuse.Scoped;
            registrator.Register(item, reuse);
            if (isToolbarButton)
            {
                registrator.RegisterMapping(toolbarButtonContract, item, ifAlreadyRegistered: IfAlreadyRegistered.AppendNotKeyed);
            }

            if (isTopLevelMenu)
            {
                registrator.RegisterMapping(positionedMenuContract, item, ifAlreadyRegistered: IfAlreadyRegistered.AppendNotKeyed);
            }
        }
    }
}
