using System.Threading.Tasks;
using Avalonia.Media;
using SkyCD.SDK.Capabilities.Ui;
using SkyCD.UI.Dialogs;
using SharedQuestionDialog = SkyCD.UI.Dialogs.QuestionDialog;

namespace SkyCD.UI.Controls.Dialogs;

/// <summary>A shared Yes/No dialog. Escape and closing the window both decline.</summary>
public static class QuestionDialog
{
    public static Task<bool> ShowAsync(string title, string question, QuestionIcon icon = QuestionIcon.None) =>
        ShowCoreAsync(title, question, QuestionIconArtwork.Load(icon));

    /// <summary>Shows a Unicode emoji rendered by Twemoji beside the question.</summary>
    public static Task<bool> ShowAsync(string title, string question, string icon) =>
        ShowCoreAsync(title, question, QuestionIconArtwork.Load(icon));

    private static async Task<bool> ShowCoreAsync(string title, string question, IImage? icon)
    {
        var dialog = new SharedQuestionDialog(title, question, QuestionButtons.YesNo, null, icon, null, preferNegative: true);
        return await dialog.ShowModalAsync() == QuestionResult.Yes;
    }
}
