using SkyCD.Documents;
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
            await new MissingDataWindow(files, editor.WithRules(rules), descriptions, metadata).ShowDialog(this);
            viewModel?.RefreshMissingData();
        });
}
