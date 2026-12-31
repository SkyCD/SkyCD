using System;
using System.IO;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using SkyCD.UI.Dialogs;

namespace SkyCD.App.Views;

internal static class DiagnosticFileSave
{
    internal static async Task SaveAsync(Window owner, FilePickerSaveOptions options, Func<Stream, Task> write,
        string saved, string failed, Action<string> showFeedback)
    {
        try
        {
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
    }
}
