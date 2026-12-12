using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;

namespace SkyCD.UI.Controls.Inputs;

/// <summary>An editable local folder path with a browse button and shared validation feedback.</summary>
public partial class FolderPicker : UserControl
{
    public static readonly StyledProperty<string?> LabelProperty =
        AvaloniaProperty.Register<FolderPicker, string?>(nameof(Label));

    public static readonly StyledProperty<string?> FolderPathProperty =
        AvaloniaProperty.Register<FolderPicker, string?>(nameof(FolderPath), defaultBindingMode: BindingMode.TwoWay);

    public static readonly StyledProperty<string?> ValidationMessageProperty =
        AvaloniaProperty.Register<FolderPicker, string?>(nameof(ValidationMessage));

    public FolderPicker()
    {
        InitializeComponent();
    }

    public string? Label
    {
        get => GetValue(LabelProperty);
        set => SetValue(LabelProperty, value);
    }

    public string? FolderPath
    {
        get => GetValue(FolderPathProperty);
        set => SetValue(FolderPathProperty, value);
    }

    public string? ValidationMessage
    {
        get => GetValue(ValidationMessageProperty);
        set => SetValue(ValidationMessageProperty, value);
    }

    /// <summary>Raised after browsing selects a local folder and updates the path.</summary>
    public event EventHandler<IStorageFolder>? FolderSelected;

    private async void OnBrowseClicked(object? sender, RoutedEventArgs e)
    {
        if (TopLevel.GetTopLevel(this)?.StorageProvider is not { CanPickFolder: true } storage)
        {
            return;
        }

        var folders = await storage.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = Label,
            AllowMultiple = false
        });

        if (folders.Count > 0 && folders[0].TryGetLocalPath() is { } path && !string.IsNullOrWhiteSpace(path))
        {
            SetCurrentValue(FolderPathProperty, path);
            FolderSelected?.Invoke(this, folders[0]);
        }
    }
}
