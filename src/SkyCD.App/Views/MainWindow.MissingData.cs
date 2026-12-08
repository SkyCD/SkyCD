using DryIoc;
using SkyCD.Plugin.Host.Media;
using SkyCD.Documents;
using SkyCD.Core.DependencyInjection;
using SkyCD.Presentation.MediaCache;
using SkyCD.Presentation.ViewModels;

namespace SkyCD.App.Views;

public partial class MainWindow
{
    private void OnFillMissingDataRequested(CatalogDocument[] files, MissingDataEditor editor,
        AiDescriptionService? descriptions, CatalogMetadataWorkflow? metadata) =>
        _ = RunUiActionAsync(async () =>
        {
            var viewModel = DataContext as MainWindowViewModel;
            var rules = new RequiredFieldRules(LoadAppOptions().RequiredFieldRules, mimeTypeRegistry);
            await new MissingDataWindow(files, editor.WithRules(rules), descriptions, metadata,
                ServiceProvider.Resolve<OnlineMetadataExtensionManager>()).ShowDialog(this);
            viewModel?.RefreshMissingData();
        });
}
