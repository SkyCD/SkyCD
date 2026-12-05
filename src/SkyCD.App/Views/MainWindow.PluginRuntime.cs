using System.Linq;
using DryIoc;
using SkyCD.App.Plugins;
using SkyCD.Core.DependencyInjection;
using SkyCD.Plugin.Host.Catalog;
using SkyCD.Plugin.Host.Filtering;
using SkyCD.Plugin.Host.Indexing;
using SkyCD.Plugin.Host.Media;
using SkyCD.Plugin.Host.Menu;
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Capabilities.FileFormats;
using SkyCD.SDK.Capabilities.Media;

namespace SkyCD.App.Views;

public partial class MainWindow
{
    private void SyncPluginRuntimeState()
    {
        var options = appOptionsRepository.GetOrCreateAppOptions();
        RefreshPluginRuntimeConsumers(pluginRuntimeSynchronizer.Synchronize(options.PluginPath),
            options.AiDescriptionImplementation);
    }

    private void RefreshPluginRuntimeConsumers(FileFormatManager manager, string? descriptionImplementation)
    {
        fileFormatManager = manager;
        var descriptionManager = ServiceProvider.Resolve<DescriptionExtensionManager>();
        descriptionManager.SelectImplementation(descriptionImplementation);

        if (DataContext is MainWindowViewModel viewModel)
        {
            viewModel.RefreshPluginMenuServices(ServiceProvider.Resolve<MenuExtensionManager>());
            viewModel.RefreshCatalogFeatureServices(ServiceProvider.Resolve<CatalogFeatureExtensionManager>());
            viewModel.RefreshMediaServices(ServiceProvider.Resolve<MediaExtensionManager>(),
                ServiceProvider.Resolve<IMediaTargetMetadataProvider>(),
                ServiceProvider.Resolve<IndexWorkItemSequence>());
            viewModel.RefreshDescriptionServices(descriptionManager,
                ServiceProvider.Resolve<OnlineMetadataExtensionManager>());
            viewModel.RefreshContentFilterServices(ServiceProvider.Resolve<ContentFilterExtensionManager>());
        }

        PushFileFormatAvailability();
    }

    private void EnsureFileFormatProvidersLoaded()
    {
        if (fileFormatManager.GetReadableFormats().Count == 0)
        {
            SyncPluginRuntimeState();
            if (fileFormatManager.GetReadableFormats().Count == 0)
            {
                var availableDescriptors = pluginManager.GetAvailablePluginIds<IFileFormatPluginCapability>()
                    .Select(static id => (id, IsEnabled: true))
                    .ToArray();
                if (availableDescriptors.Length > 0)
                {
                    pluginManager.SavePluginEnabledStates(availableDescriptors);
                    SyncPluginRuntimeState();
                }
            }
        }

        // Pushed after the auto-enable fallback so installed-but-disabled plugins are reflected correctly.
        PushFileFormatAvailability();
    }

    private void PushFileFormatAvailability()
    {
        PluginRuntimeSynchronizer.PushAvailability(DataContext as MainWindowViewModel, fileFormatManager);
    }
}
