using SkyCD.Presentation.Toolbars;
using System.Linq;
using DryIoc;
using SkyCD.Presentation.MenuItems;
using SkyCD.Presentation.Menus;

namespace SkyCD.App.DependencyInjection.Registrators;

internal static class BuiltInMenuItemRegistrator
{
    internal static void RegisterServices(IRegistrator registrator)
    {
        registrator.Register<BrowserContextMenu>(Reuse.Scoped);
        registrator.Register<DetailsHeaderMenu>(Reuse.Scoped);
        registrator.Register<EditMenu>(Reuse.Scoped);
        registrator.Register<FileMenu>(Reuse.Scoped);
        registrator.Register<HelpMenu>(Reuse.Scoped);
        registrator.Register<ToolsMenu>(Reuse.Scoped);
        registrator.Register<TreeContextMenu>(Reuse.Scoped);
        registrator.Register<ViewMenu>(Reuse.Scoped);

        var contract = typeof(IBuiltInMenuItem);
        foreach (var action in contract.Assembly.GetTypes()
                     .Where(type => type.IsClass && !type.IsAbstract && contract.IsAssignableFrom(type)))
        {
            var reuse = typeof(IContextualMenuItem).IsAssignableFrom(action) ? Reuse.Transient : Reuse.Scoped;
            if (typeof(IBuiltInToolbarButton).IsAssignableFrom(action))
            {
                registrator.RegisterMany([typeof(IBuiltInToolbarButton), action], action, reuse);
            }
            else
            {
                registrator.Register(action, reuse);
            }
        }
    }
}
