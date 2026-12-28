using SkyCD.Presentation.Toolbars;
using System.Linq;
using DryIoc;
using SkyCD.Presentation.MenuItems;

namespace SkyCD.App.DependencyInjection.Registrators;

internal static class BuiltInMenuActionRegistrator
{
    internal static void RegisterServices(IRegistrator registrator)
    {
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
