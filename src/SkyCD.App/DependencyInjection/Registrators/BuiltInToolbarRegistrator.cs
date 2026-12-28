using System.Linq;
using DryIoc;
using SkyCD.Presentation.Toolbars;

namespace SkyCD.App.DependencyInjection.Registrators;

internal static class BuiltInToolbarRegistrator
{
    internal static void RegisterServices(IRegistrator registrator)
    {
        registrator.Register<FileToolbar>(Reuse.Scoped);
        var contract = typeof(BuiltInToolbarButton);
        foreach (var button in contract.Assembly.GetTypes()
                     .Where(type => type.IsClass && !type.IsAbstract && contract.IsAssignableFrom(type)))
        {
            registrator.RegisterMany([typeof(IBuiltInToolbarButton), button], button, Reuse.Scoped);
        }
    }
}
