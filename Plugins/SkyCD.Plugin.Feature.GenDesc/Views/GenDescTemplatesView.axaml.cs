using System;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Styling;
using AvaloniaEdit;
using AvaloniaEdit.CodeCompletion;
using AvaloniaEdit.TextMate;
using SkyCD.Plugin.Feature.GenDesc.Parsing;
using SkyCD.Plugin.Feature.GenDesc.ViewModels;
using TextMateSharp.Grammars;

namespace SkyCD.Plugin.Feature.GenDesc.Views;

public partial class GenDescTemplatesView : UserControl
{
    private static readonly string[] CompletionNames = TemplateFunctions.Names.Concat(
        ["Name", "Title", "Year", "Genre", "Runtime", "Director", "Cast", "Rating", "Plot", "FileName",
         "Extension", "MimeType", "SizeBytes", "Size", "Category", "CategoryTitle", "LastWriteTime",
         "if", "else", "end", "for", "in", "true", "false", "null"])
        .Order(StringComparer.OrdinalIgnoreCase).ToArray();

    private readonly TextEditor? editor;
    private TextMate.Installation? installation;
    private RegistryOptions? registryOptions;
    private GenDescTemplatesViewModel? observed;
    private bool grammarApplied;
    private bool syncingText;
    private CompletionWindow? completion;

    public GenDescTemplatesView()
    {
        InitializeComponent();
        editor = this.FindControl<TextEditor>("TemplateEditor");
        if (editor is not null)
        {
            editor.TextChanged += OnEditorTextChanged;
            editor.TextArea.TextEntered += (_, args) =>
            {
                if (args.Text is { Length: 1 } text &&
                    (GenDescCompletionData.IsIdentifierCharacter(text[0]) || text[0] == '{'))
                {
                    ShowCompletion();
                }
            };
            editor.TextArea.AddHandler(KeyDownEvent, OnEditorKeyDown, RoutingStrategies.Tunnel);
        }
        AttachedToVisualTree += (_, _) =>
        {
            observed?.RefreshMimeChoices();
            ApplyPreview();
        };
        DetachedFromVisualTree += (_, _) => completion?.Close();
        DataContextChanged += (_, _) => ObserveViewModel();
    }

    private void ObserveViewModel()
    {
        if (observed is not null)
        {
            observed.PropertyChanged -= OnViewModelChanged;
        }

        observed = DataContext as GenDescTemplatesViewModel;
        if (observed is not null)
        {
            observed.PropertyChanged += OnViewModelChanged;
        }

        SyncText();
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (string.Equals(e.PropertyName, nameof(GenDescTemplatesViewModel.EditorBody), StringComparison.Ordinal))
        {
            SyncText();
        }
    }

    private void ApplyPreview()
    {
        if (editor is null)
        {
            return;
        }

        try
        {
            registryOptions ??= GenDescTemplateHighlighting.CreateRegistryOptions(IsDarkTheme());
            installation ??= editor.InstallTextMate(registryOptions);
            if (!grammarApplied)
            {
                installation.SetGrammarFile(GenDescTemplateHighlighting.EnsureGrammarFile());
                grammarApplied = true;
            }

            installation.SetTheme(registryOptions.LoadTheme(
                IsDarkTheme() ? ThemeName.DarkPlus : ThemeName.LightPlus));
        }
        catch (Exception)
        {
            // The preview is decorative: a highlighting failure must never break the editor.
            installation = null;
        }

        SyncText();
    }

    private void SyncText()
    {
        if (editor is null)
        {
            return;
        }

        var body = observed?.EditorBody ?? string.Empty;
        if (!string.Equals(editor.Document.Text, body, StringComparison.Ordinal))
        {
            completion?.Close();
            syncingText = true;
            try { editor.Document.Text = body; }
            finally { syncingText = false; }
        }
    }

    private void OnEditorTextChanged(object? sender, EventArgs e)
    {
        if (!syncingText && editor is not null && observed is not null)
        {
            observed.EditorBody = editor.Document.Text;
        }
    }

    private void OnEditorKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Space && e.KeyModifiers == KeyModifiers.Control)
        {
            ShowCompletion();
            e.Handled = true;
        }
    }

    private void ShowCompletion()
    {
        if (editor is null || completion is not null || !editor.TextArea.Selection.IsEmpty)
        {
            return;
        }

        var end = editor.CaretOffset;
        var beforeCaret = editor.Document.GetText(0, end).AsSpan();
        var opening = beforeCaret.LastIndexOf("{{".AsSpan(), StringComparison.Ordinal);
        if (opening < 0 || beforeCaret.LastIndexOf("}}".AsSpan(), StringComparison.Ordinal) > opening)
        {
            return;
        }

        var start = end;
        while (start > opening + 2 && GenDescCompletionData.IsIdentifierCharacter(beforeCaret[start - 1]))
        {
            start--;
        }

        var prefix = beforeCaret[start..].ToString();
        if (!CompletionNames.Any(name => name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) ||
            editor.FindResource(typeof(CompletionList)) is not ControlTheme theme ||
            editor.FindResource(typeof(CompletionListBox)) is not ControlTheme listBoxTheme)
        {
            return;
        }

        var popup = new CompletionWindow(editor.TextArea)
        {
            StartOffset = start,
            ShouldUseOverlayLayer = true
        };
        // The completion popup has its own resource scope. Use the editor's local Simple theme.
        popup.CompletionList.Theme = theme;
        foreach (var suggestion in CompletionNames)
        {
            popup.CompletionList.CompletionData.Add(new GenDescCompletionData(suggestion));
        }
        completion = popup;
        popup.Closed += (_, _) => completion = null;
        popup.Show();
        popup.CompletionList.ApplyTemplate();
        popup.CompletionList.ListBox.Theme = listBoxTheme;
        popup.CompletionList.SelectItem(prefix);
    }

    private async void OnImportClick(object? sender, RoutedEventArgs e) =>
        await InvokeAsync(viewModel => viewModel.ImportAsync(CreatePicker()));

    private async void OnExportClick(object? sender, RoutedEventArgs e) =>
        await InvokeAsync(viewModel => viewModel.ExportAsync(CreatePicker()));

    private IGenDescFilePicker? CreatePicker() =>
        TopLevel.GetTopLevel(this) is { } topLevel ? new AvaloniaGenDescFilePicker(topLevel) : null;

    private async Task InvokeAsync(Func<GenDescTemplatesViewModel, Task> action)
    {
        if (DataContext is GenDescTemplatesViewModel viewModel)
        {
            await action(viewModel);
        }
    }

    private bool IsDarkTheme() => ActualThemeVariant == ThemeVariant.Dark;
}
