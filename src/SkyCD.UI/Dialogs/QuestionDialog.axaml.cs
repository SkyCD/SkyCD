using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using SkyCD.SDK.Capabilities.Ui;
using SkyCD.UI.Localization;

namespace SkyCD.UI.Dialogs;

/// <summary>Displays a question using the shared SkyCD dialog layout.</summary>
public partial class QuestionDialog : Window
{
    private QuestionResult result = QuestionResult.Cancel;

    public QuestionDialog(string title, string question, QuestionButtons buttons = QuestionButtons.YesNo,
        IReadOnlyList<string>? details = null, QuestionIcon icon = QuestionIcon.None, string? actionLabel = null)
        : this(title, question, buttons, details, QuestionIconArtwork.Load(icon), actionLabel, preferNegative: false)
    {
    }

    /// <summary>Displays a Unicode emoji rendered by Twemoji beside the message.</summary>
    public QuestionDialog(string title, string question, string icon, QuestionButtons buttons = QuestionButtons.YesNo,
        IReadOnlyList<string>? details = null, string? actionLabel = null)
        : this(title, question, buttons, details, QuestionIconArtwork.Load(icon), actionLabel, preferNegative: false)
    {
    }

    internal QuestionDialog(string title, string question, QuestionButtons questionButtons,
        IReadOnlyList<string>? details, IImage? icon, string? actionLabel, bool preferNegative)
    {
        InitializeComponent();
        Title = title;
        QuestionText.Text = question;
        MessageIcon.Source = icon;
        MessageIcon.IsVisible = MessageIcon.Source is not null;
        DetailsBorder.IsVisible = details is { Count: > 0 };
        DetailsList.ItemsSource = details;

        var ok = (QuestionResult.Ok, UiKeys.Ok);
        var yes = (QuestionResult.Yes, UiKeys.Yes);
        var no = (QuestionResult.No, UiKeys.No);
        var cancel = (QuestionResult.Cancel, UiKeys.Cancel);

        (QuestionResult Result, string Label)[] buttons = questionButtons switch
        {
            QuestionButtons.Ok => [ok],
            QuestionButtons.OkCancel => [ok, cancel],
            QuestionButtons.YesNo => [yes, no],
            QuestionButtons.YesNoCancel => [yes, no, cancel],
            QuestionButtons.SaveDiscardCancel =>
                [(QuestionResult.Save, UiKeys.Save), (QuestionResult.Discard, UiKeys.Discard), cancel],
            QuestionButtons.SaveAnywayCancel =>
                [(QuestionResult.Save, UiKeys.SaveDataLossSaveAnyway), (QuestionResult.Cancel, UiKeys.SaveDataLossDoNotSave)],
            _ => throw new ArgumentOutOfRangeException(nameof(questionButtons))
        };

        var hasCustomAction = questionButtons == QuestionButtons.OkCancel && actionLabel is not null;
        var safeDefault = hasCustomAction || questionButtons == QuestionButtons.SaveAnywayCancel;
        var defaultResult = buttons[safeDefault ? 1 : 0].Result;
        var cancelResult = questionButtons == QuestionButtons.YesNo ? QuestionResult.No : QuestionResult.Cancel;
        AddHandler(KeyDownEvent, (_, args) =>
        {
            if (!preferNegative && args.Key is (Key.Enter or Key.Escape) && args.KeyModifiers == KeyModifiers.None)
            {
                args.Handled = true;
                Complete(args.Key == Key.Enter ? defaultResult : cancelResult);
            }
        }, RoutingStrategies.Tunnel);
        foreach (var (result, label) in buttons)
        {
            var button = new Button
            {
                Content = hasCustomAction && result == QuestionResult.Ok
                    ? actionLabel
                    : LocalizationService.Current.Get(label),
                IsDefault = !preferNegative && result == defaultResult,
                IsCancel = result == cancelResult
            };
            if (preferNegative && result == QuestionResult.No)
            {
                Opened += (_, _) => button.Focus();
            }

            button.Click += (_, _) => Complete(result);
            Actions.Children.Add(button);
        }
    }

    public static Task<QuestionResult> AskAsync(string title, string question, QuestionButtons buttons = QuestionButtons.YesNo,
        IReadOnlyList<string>? details = null, QuestionIcon icon = QuestionIcon.None, string? actionLabel = null) =>
        new QuestionDialog(title, question, buttons, details, icon, actionLabel).ShowModalAsync();

    /// <summary>Shows an application-modal message with a Unicode emoji icon.</summary>
    public static Task<QuestionResult> AskAsync(string title, string question, string icon,
        QuestionButtons buttons = QuestionButtons.YesNo, IReadOnlyList<string>? details = null, string? actionLabel = null) =>
        new QuestionDialog(title, question, icon, buttons, details, actionLabel).ShowModalAsync();

    public Task<QuestionResult> ShowModalAsync() =>
        ApplicationModalWindow.ShowAsync(this, () => result);

    private void Complete(QuestionResult choice)
    {
        result = choice;
        Close(choice);
    }
}
