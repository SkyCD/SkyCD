using System.Linq;
using DryIoc;
using SkyCD.Presentation.MenuItems;
using SkyCD.Presentation.Menus;
using SkyCD.Presentation.Toolbars;

namespace SkyCD.App.DependencyInjection.Registrators;

internal static class BuiltInUserInterfaceRegistrator
{
    internal static void RegisterServices(IRegistrator registrator)
    {
        registrator.Register<BrowserContextMenu>(Reuse.Scoped);
        registrator.Register<DetailsHeaderMenu>(Reuse.Scoped);
        registrator.Register<EditMenu>(Reuse.Scoped);
        registrator.Register<FileMenu>(Reuse.Scoped);
        registrator.Register<FileToolbar>(Reuse.Scoped);
        registrator.Register<HelpMenu>(Reuse.Scoped);
        registrator.Register<ToolsMenu>(Reuse.Scoped);
        registrator.Register<TreeContextMenu>(Reuse.Scoped);
        registrator.Register<ViewMenu>(Reuse.Scoped);

        var menuItemContract = typeof(IBuiltInMenuItem);
        var toolbarButtonContract = typeof(IBuiltInToolbarButton);
        foreach (var item in menuItemContract.Assembly.GetTypes().Where(type => type.IsClass && !type.IsAbstract))
        {
            var isToolbarButton = toolbarButtonContract.IsAssignableFrom(item);
            if (!isToolbarButton && !menuItemContract.IsAssignableFrom(item))
            {
                continue;
            }

            var reuse = typeof(IContextualMenuItem).IsAssignableFrom(item) ? Reuse.Transient : Reuse.Scoped;
            registrator.Register(item, reuse);
            if (isToolbarButton)
            {
                registrator.RegisterMapping(toolbarButtonContract, item, ifAlreadyRegistered: IfAlreadyRegistered.AppendNotKeyed);
            }
        }
    }
}
