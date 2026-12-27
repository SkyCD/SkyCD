using DryIoc;
using SkyCD.Presentation.MenuItems;
using SkyCD.Presentation.ViewModels;

namespace SkyCD.App.DependencyInjection;

internal sealed class BuiltInMenuActionFactory(IResolverContext resolver)
{
    internal TAction Create<TAction>(MainWindowViewModel window, params object[] arguments)
        where TAction : class, IBuiltInMenuItem =>
        resolver.Resolve<TAction>(args: [window, .. arguments]);
}
