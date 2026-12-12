using System;
using System.Globalization;
using System.Runtime.InteropServices;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;

namespace SkyCD.UI.Controls.Inputs;

/// <summary>A spinner for whole numbers entered with digits.</summary>
public sealed class SkyNumericUpDown : NumericUpDown
{
    private TextBox? textEditor;

    static SkyNumericUpDown()
    {
        ParsingNumberStyleProperty.OverrideDefaultValue<SkyNumericUpDown>(NumberStyles.None);
        FormatStringProperty.OverrideDefaultValue<SkyNumericUpDown>("0");
    }

    protected override Type StyleKeyOverride => typeof(NumericUpDown);

    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        if (textEditor is { } previousEditor)
        {
            previousEditor.RemoveHandler(TextInputEvent, OnEditorTextInput);
            previousEditor.PastingFromClipboard -= OnEditorPaste;
        }

        base.OnApplyTemplate(e);

        textEditor = e.NameScope.Find<TextBox>("PART_TextBox");
        if (textEditor is { } editor)
        {
            editor.AddHandler(TextInputEvent, OnEditorTextInput, RoutingStrategies.Tunnel);
            editor.PastingFromClipboard += OnEditorPaste;
        }
    }

    private static void OnEditorTextInput(object? sender, TextInputEventArgs e)
    {
        if (e.Text is { } text && text.AsSpan().ContainsAnyExceptInRange('0', '9'))
        {
            e.Handled = true;
            SystemNotificationSound.PlayError();
        }
    }

    private async void OnEditorPaste(object? sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is not TextBox editor || TopLevel.GetTopLevel(editor)?.Clipboard is not { } clipboard)
        {
            return;
        }

        string? text;
        try
        {
            text = await clipboard.TryGetTextAsync();
        }
        catch (Exception exception) when (exception is ExternalException or InvalidOperationException)
        {
            return;
        }

        if (!string.IsNullOrEmpty(text) && editor == textEditor)
        {
            editor.RaiseEvent(new TextInputEventArgs { RoutedEvent = TextInputEvent, Text = text });
        }
    }
}
