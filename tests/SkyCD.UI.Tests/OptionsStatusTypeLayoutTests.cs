using System.Linq;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SkyCD.App.Views;
using SkyCD.Documents.Enum;
using SkyCD.Presentation.ViewModels;
using SkyCD.UI.Controls.Inputs;
using SkyCD.UI.Controls.SearchTextBox;
using Xunit;

namespace SkyCD.UI.Tests;

public sealed class OptionsStatusTypeLayoutTests
{
    [AvaloniaFact]
    public void DefaultOptionsWidthFitsTheFullStatusTypeSummary()
    {
        var status = new StatusVariantItemViewModel { Name = "Archived", IconGlyph = "Lucide:Archive" };
        status.SetTypeSelected(CatalogDocumentType.File, true);
        status.SetTypeSelected(CatalogDocumentType.Media, true);
        status.SetTypeSelected(CatalogDocumentType.Folder, true);
        var viewModel = new OptionsDialogViewModel(["English"]);
        viewModel.StatusVariants.Add(status);
        viewModel.SelectedTabIndex = viewModel.SettingCategories.ToList().FindIndex(category => category.BuiltInIndex == 3);

        var window = new OptionsWindow { DataContext = viewModel };
        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();

            var dropdown = Assert.Single(window.GetVisualDescendants().OfType<LabeledSelect>(),
                control => ReferenceEquals(control.ItemsSource, status.TypeOptions));
            var textBox = Assert.IsType<SearchTextBox>(dropdown.FindControl<TextBox>("SearchBox"));
            Assert.False(textBox.ShowSearchIcon);
            Assert.Equal(status.SelectedItemTypesDisplayText, textBox.PlaceholderText);
            var text = new TextLayout(textBox.PlaceholderText, new Typeface(textBox.FontFamily, textBox.FontStyle,
                textBox.FontWeight, textBox.FontStretch), textBox.FontSize, textBox.Foreground);
            var availableWidth = textBox.Bounds.Width - textBox.Padding.Left - textBox.Padding.Right;

            Assert.True(availableWidth >= text.Width,
                $"Status summary requires {text.Width}px but the field has {availableWidth}px.");
        }
        finally
        {
            window.Close();
        }
    }
}
