using System;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using SkyCD.SDK.Capabilities.Ui;
using SkyCD.UI.Localization;

namespace SkyCD.UI.Dialogs;

/// <summary>Displays a question using the shared SkyCD dialog layout.</summary>
public partial class QuestionDialog : Window
{
    public QuestionDialog(QuestionRequest request) : this(request, null)
    {
    }

    /// <summary>Labels an OK/Cancel action explicitly and defaults to Cancel.</summary>
    public QuestionDialog(QuestionRequest request, string? actionLabel) : this(request, actionLabel, null)
    {
    }

    /// <summary>Displays a message with optional artwork and an optional custom OK label.</summary>
    public QuestionDialog(QuestionRequest request, string? actionLabel, QuestionIcon? icon)
        : this(request, actionLabel, icon, preferNegative: false)
    {
    }

    internal QuestionDialog(QuestionRequest request, string? actionLabel, QuestionIcon? icon, bool preferNegative)
    {
        ArgumentNullException.ThrowIfNull(request);
        InitializeComponent();
        Title = request.Title;
        QuestionText.Text = request.Question;
        MessageIcon.Source = icon?.Load();
        MessageIcon.IsVisible = MessageIcon.Source is not null;
        DetailsBorder.IsVisible = request.Details is { Count: > 0 };
        DetailsList.ItemsSource = request.Details;

        var ok = (QuestionResult.Ok, UiKeys.Ok);
        var yes = (QuestionResult.Yes, UiKeys.Yes);
        var no = (QuestionResult.No, UiKeys.No);
        var cancel = (QuestionResult.Cancel, UiKeys.Cancel);

        (QuestionResult Result, string Label)[] buttons = request.Buttons switch
        {
            QuestionButtons.Ok => [ok],
            QuestionButtons.OkCancel => [ok, cancel],
            QuestionButtons.YesNo => [yes, no],
            QuestionButtons.YesNoCancel => [yes, no, cancel],
            QuestionButtons.SaveDiscardCancel =>
                [(QuestionResult.Save, UiKeys.Save), (QuestionResult.Discard, UiKeys.Discard), cancel],
            QuestionButtons.SaveAnywayCancel =>
                [(QuestionResult.Save, UiKeys.SaveDataLossSaveAnyway), (QuestionResult.Cancel, UiKeys.SaveDataLossDoNotSave)],
            _ => throw new ArgumentOutOfRangeException(nameof(request))
        };

        var hasCustomAction = request.Buttons == QuestionButtons.OkCancel && actionLabel is not null;
        var safeDefault = hasCustomAction || request.Buttons == QuestionButtons.SaveAnywayCancel;
        var defaultResult = buttons[safeDefault ? 1 : 0].Result;
        var cancelResult = request.Buttons == QuestionButtons.YesNo ? QuestionResult.No : QuestionResult.Cancel;
        AddHandler(KeyDownEvent, (_, args) =>
        {
            if (!preferNegative && args.Key is (Key.Enter or Key.Escape) && args.KeyModifiers == KeyModifiers.None)
            {
                args.Handled = true;
                Close(args.Key == Key.Enter ? defaultResult : cancelResult);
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

            button.Click += (_, _) => Close(result);
            Actions.Children.Add(button);
        }
    }

    public static Task<QuestionResult> AskAsync(Window owner, QuestionRequest request) =>
        AskAsync(owner, request, null);

    public static Task<QuestionResult> AskAsync(Window owner, QuestionRequest request, QuestionIcon? icon) =>
        new QuestionDialog(request, null, icon).ShowDialog<QuestionResult>(owner);
}
