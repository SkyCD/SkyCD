using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Input;
using Avalonia.Automation;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Data.Converters;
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

    public static readonly StyledProperty<string?> PathNameProperty =
        AvaloniaProperty.Register<FolderPicker, string?>(nameof(PathName));

    public static readonly StyledProperty<string?> BrowseTextProperty =
        AvaloniaProperty.Register<FolderPicker, string?>(nameof(BrowseText));

    public static readonly StyledProperty<bool> BrowseBelowProperty =
        AvaloniaProperty.Register<FolderPicker, bool>(nameof(BrowseBelow));

    public static readonly StyledProperty<bool> ValidationBelowProperty =
        AvaloniaProperty.Register<FolderPicker, bool>(nameof(ValidationBelow));

    public static readonly StyledProperty<ICommand?> SubmitPathCommandProperty =
        AvaloniaProperty.Register<FolderPicker, ICommand?>(nameof(SubmitPathCommand));

    public static readonly StyledProperty<string?> PickerTitleProperty =
        AvaloniaProperty.Register<FolderPicker, string?>(nameof(PickerTitle));

    public FolderPicker()
    {
        InitializeComponent();
        LabeledField.Bind(LabeledInput.TooltipProperty, new MultiBinding
        {
            Bindings =
            {
                new Binding(nameof(ValidationBelow)) { Source = this },
                new Binding(nameof(ValidationMessage)) { Source = this }
            },
            Converter = new FuncMultiValueConverter<object, string?>(values =>
                values.FirstOrDefault() is true ? null : values.LastOrDefault() as string)
        });
        PathEditor.Bind(AutomationProperties.NameProperty, new MultiBinding
        {
            Bindings =
            {
                new Binding(nameof(PathName)) { Source = this },
                new Binding(nameof(Label)) { Source = this }
            },
            Converter = new FuncMultiValueConverter<string?, string?>(names =>
                names.FirstOrDefault(name => !string.IsNullOrEmpty(name)))
        });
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

    public string? PathName
    {
        get => GetValue(PathNameProperty);
        set => SetValue(PathNameProperty, value);
    }

    public string? BrowseText
    {
        get => GetValue(BrowseTextProperty);
        set => SetValue(BrowseTextProperty, value);
    }

    public bool BrowseBelow
    {
        get => GetValue(BrowseBelowProperty);
        set => SetValue(BrowseBelowProperty, value);
    }

    public bool ValidationBelow
    {
        get => GetValue(ValidationBelowProperty);
        set => SetValue(ValidationBelowProperty, value);
    }

    public ICommand? SubmitPathCommand
    {
        get => GetValue(SubmitPathCommandProperty);
        set => SetValue(SubmitPathCommandProperty, value);
    }

    public string? PickerTitle
    {
        get => GetValue(PickerTitleProperty);
        set => SetValue(PickerTitleProperty, value);
    }

    /// <summary>Overrides native browsing when the caller provides its own selection workflow.</summary>
    public event EventHandler<RoutedEventArgs>? BrowseRequested;

    /// <summary>Raised after browsing selects a local folder and updates the path.</summary>
    public event EventHandler<IStorageFolder>? FolderSelected;

    /// <summary>Focuses the editable path, for example after a validation failure.</summary>
    public bool FocusPath() => PathEditor.Focus();

    private async void OnBrowseClicked(object? sender, RoutedEventArgs e)
    {
        if (BrowseRequested is { } browse)
        {
            browse(this, e);
            return;
        }

        if (TopLevel.GetTopLevel(this)?.StorageProvider is not { CanPickFolder: true } storage)
        {
            return;
        }

        using var startFolder = await TryGetStartFolderAsync(storage);
        var folders = await storage.OpenFolderPickerAsync(new FolderPickerOpenOptions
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

    private async Task<IStorageFolder?> TryGetStartFolderAsync(IStorageProvider storage)
    {
        if (string.IsNullOrWhiteSpace(FolderPath))
        {
            return null;
        }

        try
        {
            return await storage.TryGetFolderFromPathAsync(FolderPath.Trim());
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // Let the picker use its default location if the current path cannot be opened.
            return null;
        }
    }
}
