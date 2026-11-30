using System;
using Avalonia.Controls;
using Avalonia.Media;
using AvaloniaEdit.CodeCompletion;
using AvaloniaEdit.Document;
using AvaloniaEdit.Editing;

namespace SkyCD.Plugin.Feature.GenDesc.Views;

internal sealed class GenDescCompletionData(string text) : ICompletionData
{
    public IImage? Image => null;
    public string Text => text;
    public object Content
    {
        get
        {
            if (text is not ("if" or "else" or "end" or "for" or "in" or "true" or "false" or "null" or
                "extends" or "block" or "endblock" or "parent"))
            {
                return text;
            }

            var label = new TextBlock { Text = text };
            label.Bind(TextBlock.ForegroundProperty, label.GetResourceObservable("ThemeAccentBrush"));
            return label;
        }
    }
    public object? Description => null;
    public double Priority => 0;

    internal static bool IsIdentifierCharacter(char character) => char.IsLetterOrDigit(character) || character == '_';

    public void Complete(TextArea textArea, ISegment completionSegment, EventArgs insertionRequestEventArgs)
    {
        var document = textArea.Document;
        var end = completionSegment.EndOffset;
        while (end < document.TextLength && IsIdentifierCharacter(document.GetCharAt(end)))
        {
            end++;
        }

        document.Replace(completionSegment.Offset, end - completionSegment.Offset, Text);
        textArea.Caret.Offset = completionSegment.Offset + Text.Length;
    }
}
