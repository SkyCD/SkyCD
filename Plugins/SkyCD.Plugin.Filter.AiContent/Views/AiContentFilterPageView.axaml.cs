using System;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Platform.Storage;
using SkyCD.Plugin.Filter.AiContent.ViewModels;

namespace SkyCD.Plugin.Filter.AiContent.Views;

/// <summary>
/// Prompt editor for the AI content filter page. The prompt box fills the remaining page space
/// and accepts dropped files, inserting their names into the prompt text.
/// </summary>
public partial class AiContentFilterPageView : UserControl
{
    public AiContentFilterPageView()
    {
        InitializeComponent();
        var promptBox = this.FindControl<TextBox>("PromptBox");
        if (promptBox is not null)
        {
            DragDrop.SetAllowDrop(promptBox, true);
            promptBox.AddHandler(DragDrop.DropEvent, OnPromptDrop);
        }
    }

    private void OnPromptDrop(object? sender, DragEventArgs e)
    {
        try
        {
            var names = (e.DataTransfer.TryGetFiles() ?? [])
                .Select(static file => file.TryGetLocalPath() ?? file.Name)
                .Where(static name => !string.IsNullOrWhiteSpace(name))
                .ToArray();
            if (names.Length == 0)
            {
                return;
            }

            if (DataContext is AiContentFilterPageViewModel viewModel)
            {
                var insert = string.Join(Environment.NewLine, names);
                viewModel.Prompt = string.IsNullOrWhiteSpace(viewModel.Prompt)
                    ? insert
                    : viewModel.Prompt.TrimEnd() + Environment.NewLine + insert;
            }
        }
        catch (Exception)
        {
            // A drop that cannot be read must never break the prompt editor.
        }
    }
}
