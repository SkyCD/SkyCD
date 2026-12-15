using SkyCD.Presentation.Localization;
using System.Linq;
using System.Threading.Tasks;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Capabilities.Ui;
using SkyCD.UI.Dialogs;
using SkyCD.UI.Localization;

namespace SkyCD.App.Views;

public partial class MainWindow
{
    private void OnSourcePathsRequested(object? sender, SourcePathsDialogRequestedEventArgs e) =>
        _ = RunUiActionAsync(() => SourcePathsRequestedAsync(e));

    private async Task SourcePathsRequestedAsync(SourcePathsDialogRequestedEventArgs e)
    {
        var localization = LocalizationService.Current;
        var dialogVm = e.Dialog;
        var question = dialogVm.AttemptedPaths.Count > 0
            ? localization.Format(AppUiKeys.OpenFromOriginalLocationNotFound, dialogVm.ItemName)
            : localization.Format(AppUiKeys.OpenFromOriginalLocationNoSource, dialogVm.ItemName);
        var details = dialogVm.AttemptedPaths
            .Select(path => localization.Format(AppUiKeys.OpenFromOriginalLocationSourcePath, path))
            .ToList();

        var answer = await QuestionDialog.AskAsync(
            localization.Get(AppUiKeys.OpenFromOriginalLocation), question, QuestionButtons.YesNo, details, QuestionIcon.Warning);
        if (answer != QuestionResult.Yes)
        {
            e.Complete(false, []);
            return;
        }

        var dialog = new AdditionalSourcePathsWindow { DataContext = dialogVm };
        if (await dialog.ShowDialog<bool?>(this) != true || !dialogVm.TryCollectPaths(out var paths))
        {
            e.Complete(false, []);
            return;
        }

        e.Complete(true, paths);
    }
}
