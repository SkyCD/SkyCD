using System;
using System.Reflection;
using System.Linq;
using DryIoc;
using SkyCD.Presentation.Menus;
using SkyCD.Presentation.Toolbars;
using SkyCD.SDK.UI.Menu;
using SkyCD.SDK.UI.Toolbars;

namespace SkyCD.App.DependencyInjection.Registrators;

internal static class BuiltInUserInterfaceRegistrator
{
    internal static void RegisterServices(IRegistrator registrator)
    {
        var menuItemContract = typeof(IBuiltInMenuItem);
        var toolbarButtonContract = typeof(IToolbarButton);
        var positionedMenuContract = typeof(IPositionedMenuItem);
        foreach (var item in menuItemContract.Assembly.GetTypes().Where(type => type.IsClass && !type.IsAbstract
            && type.Namespace?.StartsWith("SkyCD.Presentation.", StringComparison.Ordinal) == true))
        {
            var isToolbarButton = toolbarButtonContract.IsAssignableFrom(item)
                && item.IsDefined(typeof(ToolbarCategoryAttribute));
            var isMenuRoot = typeof(BuiltInMenuRoot).IsAssignableFrom(item);
            if (!isToolbarButton && !isMenuRoot && !menuItemContract.IsAssignableFrom(item)
                && !typeof(IToolbar).IsAssignableFrom(item))
            {
                continue;
            }

            var reuse = typeof(IContextualMenuItem).IsAssignableFrom(item) ? Reuse.Transient : Reuse.Scoped;
            registrator.Register(item, reuse);
            if (isToolbarButton)
            {
                registrator.RegisterMapping(toolbarButtonContract, item, ifAlreadyRegistered: IfAlreadyRegistered.AppendNotKeyed);
            }

            if (isMenuRoot)
            {
                registrator.RegisterMapping(positionedMenuContract, item, ifAlreadyRegistered: IfAlreadyRegistered.AppendNotKeyed);
            }
        }
    }
}
