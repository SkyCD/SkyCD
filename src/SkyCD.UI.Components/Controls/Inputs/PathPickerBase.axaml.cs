using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Input;
using Avalonia.Automation;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Data.Converters;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using SkyCD.UI.Localization;

namespace SkyCD.UI.Controls.Inputs;

/// <summary>Shared appearance and keyboard behavior for local path pickers.</summary>
public abstract partial class PathPickerBase : UserControl
{
    public static readonly StyledProperty<string?> LabelProperty =
        AvaloniaProperty.Register<PathPickerBase, string?>(nameof(Label));

    public static readonly StyledProperty<string?> ValidationMessageProperty =
        AvaloniaProperty.Register<PathPickerBase, string?>(nameof(ValidationMessage));

    public static readonly StyledProperty<string?> PathNameProperty =
        AvaloniaProperty.Register<PathPickerBase, string?>(nameof(PathName));

    public static readonly StyledProperty<bool> BrowseBelowProperty =
        AvaloniaProperty.Register<PathPickerBase, bool>(nameof(BrowseBelow));

    public static readonly StyledProperty<bool> ValidationBelowProperty =
        AvaloniaProperty.Register<PathPickerBase, bool>(nameof(ValidationBelow));

    public static readonly StyledProperty<ICommand?> SubmitPathCommandProperty =
        AvaloniaProperty.Register<PathPickerBase, ICommand?>(nameof(SubmitPathCommand));

    public static readonly StyledProperty<string?> PickerTitleProperty =
        AvaloniaProperty.Register<PathPickerBase, string?>(nameof(PickerTitle));

    public static readonly DirectProperty<PathPickerBase, string?> ValidationFeedbackProperty =
        AvaloniaProperty.RegisterDirect<PathPickerBase, string?>(nameof(ValidationFeedback), picker => picker.ValidationFeedback);

    private string? validationFeedback;

    protected PathPickerBase(string pathPropertyName, string browseNameKey)
    {
        InitializeComponent();
        PathEditor.Bind(TextBox.TextProperty, new Binding(pathPropertyName)
        {
            Source = this,
            Mode = BindingMode.TwoWay,
            UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged
        });
        BrowseButton.Bind(AutomationProperties.NameProperty, TranslateExtension.CreateBinding(browseNameKey));
        LabeledField.Bind(LabeledInput.TooltipProperty, new MultiBinding
        {
            Bindings =
            {
                new Binding(nameof(ValidationBelow)) { Source = this },
                new Binding(nameof(ValidationFeedback)) { Source = this }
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

    public string? ValidationFeedback => validationFeedback;

    /// <summary>Focuses the editable path, for example after a validation failure.</summary>
    public bool FocusPath() => PathEditor.Focus();

    protected virtual string? GetValidationFeedback() => ValidationMessage;

    protected void RefreshValidationFeedback() =>
        SetAndRaise(ValidationFeedbackProperty, ref validationFeedback, GetValidationFeedback());

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ValidationMessageProperty)
        {
            RefreshValidationFeedback();
        }
    }

    protected virtual bool ValidateOnSubmit() => true;

    protected abstract Task BrowseAsync(IStorageProvider storage);

    private void OnPathKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || e.KeyModifiers != KeyModifiers.None)
        {
            return;
        }

        if (!ValidateOnSubmit())
        {
            e.Handled = true;
        }
        else if (SubmitPathCommand is { } command && command.CanExecute(null))
        {
            e.Handled = true;
            command.Execute(null);
        }
    }

    private async void OnBrowseClicked(object? sender, RoutedEventArgs e)
    {
        if (BrowseRequested is { } browse)
        {
            browse(this, e);
            return;
        }

        if (TopLevel.GetTopLevel(this)?.StorageProvider is { } storage)
        {
            await BrowseAsync(storage);
        }
    }

    protected static async Task<IStorageFolder?> TryGetStartFolderAsync(IStorageProvider storage, string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        try
        {
            return await storage.TryGetFolderFromPathAsync(path);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // Let the picker use its default location if the current path cannot be opened.
            return null;
        }
    }
}
