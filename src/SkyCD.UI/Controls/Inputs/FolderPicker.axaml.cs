using System;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Platform.Storage;
using SkyCD.UI.Dialogs;
using SkyCD.UI.Localization;

namespace SkyCD.UI.Controls.Inputs;

/// <summary>An editable local folder path with a browse button and shared validation feedback.</summary>
public class FolderPicker : PathPickerBase
{
    public static readonly StyledProperty<string?> FolderPathProperty =
        AvaloniaProperty.Register<FolderPicker, string?>(nameof(FolderPath), defaultBindingMode: BindingMode.TwoWay);

    public FolderPicker() : base(nameof(FolderPath), UiKeys.BrowseFolder)
    {
    }

    public string? FolderPath
    {
        get => GetValue(FolderPathProperty);
        set => SetValue(FolderPathProperty, value);
    }

    /// <summary>Raised after browsing selects a local folder and updates the path.</summary>
    public event EventHandler<IStorageFolder>? FolderSelected;

    protected override async Task BrowseAsync(IStorageProvider storage)
    {
        if (!storage.CanPickFolder || TopLevel.GetTopLevel(this) is not { } owner)
        {
            return;
        }

        using var startFolder = await TryGetStartFolderAsync(storage, FolderPath?.Trim());
        if (!ReferenceEquals(owner, TopLevel.GetTopLevel(this)) || !IsEffectivelyVisible)
        {
            return;
        }

        var folders = await ModalStoragePicker.OpenFolderAsync(owner, new FolderPickerOpenOptions
        {
            Title = PickerTitle ?? Label ?? PathName,
            AllowMultiple = false,
            SuggestedStartLocation = startFolder
        });

        try
        {
            if (folders.Count > 0 && folders[0].TryGetLocalPath() is { } path && !string.IsNullOrWhiteSpace(path))
            {
                SetCurrentValue(FolderPathProperty, path);
                FolderSelected?.Invoke(this, folders[0]);
            }
        }
        finally
        {
            foreach (var folder in folders)
            {
                if (!ReferenceEquals(folder, startFolder))
                {
                    folder.Dispose();
                }
            }
        }
    }
}
