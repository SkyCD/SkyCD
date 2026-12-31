using System;
using System.IO;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using SkyCD.UI.Dialogs;

namespace SkyCD.App.Views;

internal static class DiagnosticFileSave
{
    internal static void Configure(Window owner, Button button,
        Func<(FilePickerSaveOptions Options, Func<Stream, Task> Write)> createExport,
        string saved, string failed, Action<string> showFeedback)
    {
        button.Click += async (_, _) =>
        {
            button.IsEnabled = false;
            try
            {
                var (options, write) = createExport();
                using (var file = await ModalStoragePicker.SaveFileAsync(owner, options))
                {
                    if (file is null)
                    {
                        return;
                    }

                    await using var stream = await file.OpenWriteAsync();
                    stream.SetLength(0);
                    await write(stream);
                }

                showFeedback(saved);
            }
            catch (Exception)
            {
                showFeedback(failed);
            }
            finally
            {
                button.IsEnabled = true;
            }
        };
    }
}
