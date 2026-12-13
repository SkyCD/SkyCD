using System.Threading.Tasks;
using SkyCD.SDK.Capabilities.Ui;
using SkyCD.UI.Dialogs;
using SharedQuestionDialog = SkyCD.UI.Dialogs.QuestionDialog;

namespace SkyCD.UI.Controls.Dialogs;

/// <summary>A shared Yes/No dialog. Escape and closing the window both decline.</summary>
public static class QuestionDialog
{
    public static async Task<bool> ShowAsync(string title, string question, QuestionIcon? icon = null)
    {
        var dialog = new SharedQuestionDialog(title, question, QuestionButtons.YesNo, null, icon, null, preferNegative: true);
        return await dialog.ShowModalAsync() == QuestionResult.Yes;
    }
}
