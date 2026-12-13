using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Platform.Storage;

namespace SkyCD.UI.Dialogs;

/// <summary>Keeps the owning window unavailable while a native storage picker is open.</summary>
public static class ModalStoragePicker
{
    public static Task<IReadOnlyList<IStorageFile>> OpenFileAsync(TopLevel owner, FilePickerOpenOptions options) =>
        ShowAsync<IReadOnlyList<IStorageFile>>(owner, storage => storage.OpenFilePickerAsync(options), []);

    public static Task<IStorageFile?> SaveFileAsync(TopLevel owner, FilePickerSaveOptions options) =>
        ShowAsync<IStorageFile?>(owner, storage => storage.SaveFilePickerAsync(options), null);

    public static Task<IReadOnlyList<IStorageFolder>> OpenFolderAsync(TopLevel owner, FolderPickerOpenOptions options) =>
        ShowAsync<IReadOnlyList<IStorageFolder>>(owner, storage => storage.OpenFolderPickerAsync(options), []);

    private static async Task<TResult> ShowAsync<TResult>(
        TopLevel owner, Func<IStorageProvider, Task<TResult>> showPicker, TResult cancelled)
    {
        if (!owner.IsEnabled)
        {
            return cancelled;
        }

        // Some desktop providers let input reach the parent even with an owner handle.
        var window = owner as Window;
        owner.SetCurrentValue(TopLevel.IsEnabledProperty, false);
        if (window is not null)
        {
            window.Closing += PreventUserClose;
        }

        try
        {
            return await showPicker(owner.StorageProvider);
        }
        finally
        {
            if (window is not null)
            {
                window.Closing -= PreventUserClose;
            }

            owner.SetCurrentValue(TopLevel.IsEnabledProperty, true);
        }
    }

    private static void PreventUserClose(object? sender, WindowClosingEventArgs e)
    {
        if (!e.IsProgrammatic && e.CloseReason == WindowCloseReason.WindowClosing)
        {
            e.Cancel = true;
        }
    }
}
