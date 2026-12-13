using System.Threading.Tasks;
using Avalonia.Controls;
using SkyCD.SDK.Capabilities.Ui;
using SkyCD.UI.Dialogs;
using SharedQuestionDialog = SkyCD.UI.Dialogs.QuestionDialog;

namespace SkyCD.UI.Controls.Dialogs;

/// <summary>A shared Yes/No dialog. Escape and closing the window both decline.</summary>
public static class QuestionDialog
{
    public static Task<bool> ShowAsync(Window owner, string title, string question) =>
        ShowAsync(owner, title, question, null);

    public static async Task<bool> ShowAsync(Window owner, string title, string question, QuestionIcon? icon)
    {
        var request = new QuestionRequest(title, question, QuestionButtons.YesNo);
        var dialog = new SharedQuestionDialog(request, null, icon, preferNegative: true);
        return await dialog.ShowDialog<QuestionResult>(owner) == QuestionResult.Yes;
    }
}
