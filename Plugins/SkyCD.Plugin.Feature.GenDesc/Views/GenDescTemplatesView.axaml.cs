using SkyCD.SDK.Properties;
using System;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using AvaloniaEdit;
using AvaloniaEdit.CodeCompletion;
using AvaloniaEdit.TextMate;
using SkyCD.Plugin.Feature.GenDesc.Parsing;
using SkyCD.Plugin.Feature.GenDesc.Localization;
using SkyCD.Plugin.Feature.GenDesc.Rendering;
using SkyCD.Plugin.Feature.GenDesc.ViewModels;
using SkyCD.UI.Dialogs;
using QuestionDialog = SkyCD.UI.Controls.Dialogs.QuestionDialog;
using SkyCD.UI.Localization;
using TextMateSharp.Grammars;

namespace SkyCD.Plugin.Feature.GenDesc.Views;

public partial class GenDescTemplatesView : UserControl
{
    private static readonly string[] CompletionNames = TemplateFunctions.Names.Concat(
        ["Name", "Title", "Year", "Genre", "Runtime", "Director", "Cast", "Rating", "Plot", "Size",
         KnownPropertyKeys.FullName, KnownPropertyKeys.LastWriteTime, KnownPropertyKeys.CreationTime, KnownPropertyKeys.MimeType, "Category", "CategoryTitle",
         "if", "else", "end", "for", "in", "true", "false", "null", "translate"])
        .Order(StringComparer.OrdinalIgnoreCase).ToArray();
    private static readonly string[] NfoCompletionNames = CompletionNames
        .Concat(["extends", "block", "endblock", "parent"])
        .Order(StringComparer.OrdinalIgnoreCase).ToArray();

    private readonly TextEditor? editor;
    private readonly TextBox? preview;
    private double normalPreviewFontSize;
    private TextMate.Installation? installation;
    private RegistryOptions? registryOptions;
    private GenDescTemplatesViewModel? observed;
    private bool grammarApplied;
    private ThemeName? highlightingTheme;
    private bool syncingText;
    private CompletionWindow? completion;
    private DispatcherOperation? pendingHighlighting;

    public GenDescTemplatesView()
    {
        InitializeComponent();
        editor = this.FindControl<TextEditor>("TemplateEditor");
        preview = this.FindControl<TextBox>("TemplatePreview");
        if (preview is not null)
        {
            preview.SizeChanged += (_, _) => FitNfoPreview();
            preview.AddHandler(ScrollViewer.ScrollChangedEvent, (_, args) =>
            {
                if (args.ViewportDelta.X != 0)
                {
                    FitNfoPreview();
                }
            });
        }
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
            pendingHighlighting = Dispatcher.UIThread.InvokeAsync(ApplyHighlighting, DispatcherPriority.Background);
            FitNfoPreview();
        };
        DetachedFromVisualTree += (_, _) =>
        {
            pendingHighlighting?.Abort();
            pendingHighlighting = null;
            completion?.Close();
        };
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
        FitNfoPreview();
    }

    private void FitNfoPreview()
    {
        if (preview is null || observed?.IsNfoPage != true || preview.Bounds.Width <= 0)
        {
            return;
        }

        if (normalPreviewFontSize <= 0)
        {
            normalPreviewFontSize = preview.FontSize;
        }

        var scroller = preview.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault();
        var width = preview.Bounds.Width - preview.Padding.Left - preview.Padding.Right -
            preview.BorderThickness.Left - preview.BorderThickness.Right;
        if (scroller is { Viewport.Width: > 0 })
        {
            width = Math.Min(width, scroller.Viewport.Width);
        }

        var line = new FormattedText(new string('M', NfoPreview.Columns), CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight, new Typeface(preview.FontFamily), normalPreviewFontSize, Brushes.Black);
        if (width > 0 && line.Width > 0)
        {
            var fitted = Math.Max(1, Math.Floor(normalPreviewFontSize * width / line.Width * 10) / 10);
            preview.FontSize = Math.Min(normalPreviewFontSize, fitted);
        }
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (string.Equals(e.PropertyName, nameof(GenDescTemplatesViewModel.EditorBody), StringComparison.Ordinal))
        {
            SyncText();
        }
    }

    private void ApplyHighlighting()
    {
        if (editor is null || !this.IsAttachedToVisualTree())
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

            var theme = IsDarkTheme() ? ThemeName.DarkPlus : ThemeName.LightPlus;
            if (highlightingTheme != theme)
            {
                installation.SetTheme(registryOptions.LoadTheme(theme));
                highlightingTheme = theme;
            }
        }
        catch (Exception)
        {
            // The preview is decorative: a highlighting failure must never break the editor.
            installation = null;
            grammarApplied = false;
            highlightingTheme = null;
        }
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
        var suggestions = observed?.IsNfoPage == true ? NfoCompletionNames : CompletionNames;
        if (!suggestions.Any(name => name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) ||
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
        foreach (var suggestion in suggestions)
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

    private void OnNewClick(object? sender, RoutedEventArgs e)
    {
        observed?.NewCommand.Execute(null);
        editor?.TextArea.Focus();
    }

    private void OnTemplateActionsClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: GenDescTemplateTreeNode node } button ||
            observed is not { } viewModel)
        {
            return;
        }

        var menu = new MenuFlyout();
        if (node.Template is not null)
        {
            var duplicate = new MenuItem { Header = GenDescKeys.Text.Get(GenDescKeys.Duplicate) };
            duplicate.Click += (_, _) =>
            {
                viewModel.SelectedTreeNode = node;
                viewModel.DuplicateCommand.Execute(null);
                editor?.TextArea.Focus();
            };
            menu.Items.Add(duplicate);
        }

        var export = new MenuItem { Header = GenDescKeys.Text.Get(GenDescKeys.Export) };
        export.Click += async (_, _) =>
        {
            viewModel.SelectedTreeNode = node;
            await viewModel.ExportAsync(CreatePicker());
        };
        menu.Items.Add(export);

        if (node.Template is not null)
        {
            var delete = new MenuItem { Header = GenDescKeys.Text.Get(GenDescKeys.Delete) };
            delete.Click += async (_, _) =>
            {
                if (TopLevel.GetTopLevel(this) is Window owner &&
                    await QuestionDialog.ShowAsync(owner, GenDescKeys.Text.Get(GenDescKeys.Delete),
                        GenDescKeys.Text.Format(GenDescKeys.ConfirmDelete, node.Title), QuestionIcon.Warning))
                {
                    viewModel.SelectedTreeNode = node;
                    viewModel.DeleteCommand.Execute(null);
                }
            };
            menu.Items.Add(delete);
        }

        menu.ShowAt(button);
    }

    private async void OnDiscardClick(object? sender, RoutedEventArgs e)
    {
        if (observed is { } viewModel && TopLevel.GetTopLevel(this) is Window owner &&
            await QuestionDialog.ShowAsync(owner, GenDescKeys.Text.Get(GenDescKeys.Reload),
                GenDescKeys.Text.Get(GenDescKeys.ConfirmDiscard), QuestionIcon.Warning))
        {
            viewModel.ReloadCommand.Execute(null);
        }
    }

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
