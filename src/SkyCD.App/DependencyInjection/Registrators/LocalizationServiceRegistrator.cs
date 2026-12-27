using DryIoc;
using SkyCD.Plugin.Runtime.Factories;
using SkyCD.UI.Localization;

namespace SkyCD.App.DependencyInjection.Registrators;

internal static class LocalizationServiceRegistrator
{
    internal static void RegisterServices(IRegistrator registrator)
    {
        registrator.RegisterDelegate<LocalizationService>(static _ =>
        {
            var localizer = LocalizationService.Current;
            RegisterEmbeddedCatalogs(localizer);
            return localizer;
        }, Reuse.Singleton);
        registrator.RegisterMapping<ILocalizationService, LocalizationService>();
    }

    internal static void RegisterEmbeddedCatalogs(LocalizationService localizer)
    {
        var assembly = typeof(LocalizationServiceRegistrator).Assembly;
        localizer.RegisterEmbeddedCoreCatalog(assembly, "SkyCD.Core.Translations.");
        localizer.RegisterEmbeddedCoreCatalog(assembly, "SkyCD.App.Translations.");
        localizer.RegisterEmbeddedCoreCatalog(assembly, "SkyCD.Presentation.Translations.");
    }

    internal static void RegisterPluginTranslationResolver(IRegistrator registrator, LocalizationService localizer) =>
        registrator.RegisterInstance<PluginTranslationResolver>(
            namespaceName =>
            {
                var scope = localizer.ForNamespace(namespaceName);
                return (key => scope.Get(key), (key, arguments) => scope.Format(key, arguments));
            }, ifAlreadyRegistered: IfAlreadyRegistered.Replace);
}
