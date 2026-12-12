using System.Linq;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SkyCD.App.Views;
using SkyCD.Documents.Enum;
using SkyCD.Presentation.ViewModels;
using SkyCD.UI.Controls.SearchTextBox;
using SkyCD.UI.Controls.Selectors.MultiSelectDropdown;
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

            var dropdown = Assert.Single(window.GetVisualDescendants().OfType<MultiSelectDropdown>(),
                control => !control.IsIconPicker && ReferenceEquals(control.ItemsSource, status.TypeOptions));
            var textBox = Assert.IsType<SearchTextBox>(dropdown.FindControl<TextBox>("InlineSearchTextBox"));
            Assert.Equal(status.SelectedItemTypesDisplayText, textBox.Text);
            var presenter = Assert.Single(textBox.GetVisualDescendants().OfType<TextPresenter>());
            var text = new TextLayout(textBox.Text, new Typeface(textBox.FontFamily, textBox.FontStyle,
                textBox.FontWeight, textBox.FontStretch), textBox.FontSize, textBox.Foreground);

            Assert.True(presenter.Bounds.Width >= text.Width,
                $"Status summary requires {text.Width}px but the field has {presenter.Bounds.Width}px.");
        }
        finally
        {
            window.Close();
        }
    }
}
