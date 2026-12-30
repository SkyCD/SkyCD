using System;
using System.IO;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Platform.Storage;

namespace SkyCD.App.Views;

internal sealed partial class DiagnosticDialogContent : UserControl
{
    internal DiagnosticDialogContent(string heading, string introduction, Control details, params Button[] actions)
    {
        InitializeComponent();
        Heading.Text = heading;
        Introduction.Text = introduction;
        Details.Content = details;
        foreach (var action in actions)
        {
            action.Classes.Add("text-action");
            Actions.Children.Add(action);
        }
    }

    internal void ShowFeedback(string message) => Feedback.Text = message;

    internal void ConfigureSave(Button button,
        Func<(FilePickerSaveOptions Options, Func<Stream, Task> Write)> createExport,
        string saved, string failed)
    {
        button.Click += async (_, _) =>
        {
            button.IsEnabled = false;
            try
            {
                var (options, write) = createExport();
                var owner = TopLevel.GetTopLevel(this)!;
                using (var file = await owner.StorageProvider.SaveFilePickerAsync(options))
                {
                    if (file is null)
                    {
                        return;
                    }

                    await using var stream = await file.OpenWriteAsync();
                    stream.SetLength(0);
                    await write(stream);
                }

                ShowFeedback(saved);
            }
            catch (Exception)
            {
                ShowFeedback(failed);
            }
            finally
            {
                button.IsEnabled = true;
            }
        };
    }
}
