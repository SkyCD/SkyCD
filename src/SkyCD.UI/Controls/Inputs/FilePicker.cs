using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using SkyCD.UI.Dialogs;
using SkyCD.UI.Localization;

namespace SkyCD.UI.Controls.Inputs;

/// <summary>An editable path to an existing local file with a native file browser.</summary>
public sealed class FilePicker : PathPickerBase
{
    public static readonly StyledProperty<string?> FilePathProperty =
        AvaloniaProperty.Register<FilePicker, string?>(nameof(FilePath), defaultBindingMode: BindingMode.TwoWay);

    public static readonly StyledProperty<IReadOnlyList<FilePickerFileType>?> FileTypeFilterProperty =
        AvaloniaProperty.Register<FilePicker, IReadOnlyList<FilePickerFileType>?>(nameof(FileTypeFilter));

    private static readonly StyledProperty<string?> FileErrorProperty = AvaloniaProperty.Register<FilePicker, string?>("FileError");
    private bool showFileError;
    private bool isBrowsing;

    public FilePicker() : base(nameof(FilePath), UiKeys.BrowseFile)
    {
        this.Bind(FileErrorProperty, TranslateExtension.CreateBinding(UiKeys.FilePickerRequired));
        AddHandler(LostFocusEvent, OnPickerLostFocus);
    }

    public string? FilePath
    {
        get => GetValue(FilePathProperty);
        set => SetValue(FilePathProperty, value);
    }

    /// <summary>Optional file type filters for the native selection dialog.</summary>
    public IReadOnlyList<FilePickerFileType>? FileTypeFilter
    {
        get => GetValue(FileTypeFilterProperty);
        set => SetValue(FileTypeFilterProperty, value);
    }

    /// <summary>Checks that the path identifies an existing local file and updates field feedback.</summary>
    public bool TryValidateFile()
    {
        showFileError = !IsExistingFile(FilePath);
        RefreshValidationFeedback();
        return !showFileError;
    }

    protected override bool ValidateOnSubmit() => TryValidateFile();

    protected override string? GetValidationFeedback() =>
        showFileError ? GetValue(FileErrorProperty) : base.GetValidationFeedback();

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == FilePathProperty && showFileError)
        {
            TryValidateFile();
        }
        else if (change.Property == FileErrorProperty)
        {
            RefreshValidationFeedback();
        }
    }

    protected override async Task BrowseAsync(IStorageProvider storage)
    {
        if (isBrowsing || !storage.CanOpen)
        {
            return;
        }

        isBrowsing = true;
        try
        {
            await PickFileAsync(storage);
        }
        finally
        {
            isBrowsing = false;
        }
    }

    private async Task PickFileAsync(IStorageProvider storage)
    {
        var owner = TopLevel.GetTopLevel(this);
        var path = FilePath;
        var directory = path is not null && Path.IsPathFullyQualified(path) && !path.Contains('\0')
            ? Path.GetDirectoryName(path)
            : null;
        using var startFolder = await TryGetStartFolderAsync(storage, directory);
        if (owner is null || !ReferenceEquals(owner, TopLevel.GetTopLevel(this)) || !IsEffectivelyVisible)
        {
            return;
        }

        var files = await ModalStoragePicker.OpenFileAsync(owner, new FilePickerOpenOptions
        {
            Title = PickerTitle ?? Label ?? PathName ?? LocalizationService.Current.Get(UiKeys.BrowseFile),
            AllowMultiple = false,
            SuggestedStartLocation = startFolder,
            FileTypeFilter = FileTypeFilter
        });

        try
        {
            if (ReferenceEquals(owner, TopLevel.GetTopLevel(this)) && IsEffectivelyVisible && FilePath == path &&
                files.Count > 0 && files[0].TryGetLocalPath() is { } selected && IsExistingFile(selected))
            {
                SetCurrentValue(FilePathProperty, selected);
            }
        }
        finally
        {
            foreach (var file in files)
            {
                file.Dispose();
            }
        }
    }

    private void OnPickerLostFocus(object? sender, RoutedEventArgs e)
    {
        if (e.Source is TextBox)
        {
            TryValidateFile();
        }
    }

    private static bool IsExistingFile(string? path) =>
        !string.IsNullOrWhiteSpace(path) && Path.IsPathFullyQualified(path) && File.Exists(path);
}
