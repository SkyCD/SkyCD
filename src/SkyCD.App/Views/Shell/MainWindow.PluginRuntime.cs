using SkyCD.Core.Plugins.Runtime.FileFormats;
using SkyCD.Plugin.Host.Modal;
using System.Linq;
using DryIoc;
using SkyCD.App.Plugins;
using SkyCD.Core.DependencyInjection;
using SkyCD.Plugin.Host.Catalog;
using SkyCD.Plugin.Host.Filtering;
using SkyCD.Plugin.Host.Media;
using SkyCD.Plugin.Host.Menu;
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.FileFormats.Reading;

namespace SkyCD.App.Views;

public partial class MainWindow
{
    private void SyncPluginRuntimeState()
    {
        var options = appOptionsRepository.GetOrCreateAppOptions();
        RefreshPluginRuntimeConsumers(pluginRuntimeSynchronizer.Synchronize(options.PluginPath));
    }

    private void RefreshPluginRuntimeConsumers(FileFormatManager manager)
    {
        fileFormatManager = manager;

        if (DataContext is MainWindowViewModel viewModel)
        {
            viewModel.RefreshPluginMenuServices(ServiceProvider.Resolve<MenuExtensionManager>());
            viewModel.RefreshPluginModalServices(ServiceProvider.Resolve<ModalExtensionManager>());
            viewModel.RefreshCatalogFeatureServices(ServiceProvider.Resolve<CatalogFeatureExtensionManager>());
            App.RefreshMediaServices(viewModel);
            viewModel.RefreshMetadataWorkflow(ServiceProvider.Resolve<MediaExtensionManager>());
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
                var availableDescriptors = pluginManager.GetAvailablePluginIds<IFileReaderCapability>()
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
