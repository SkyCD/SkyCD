using System.Globalization;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SkyCD.App.Views;
using SkyCD.Presentation.Search;
using SkyCD.Presentation.ViewModels;
using SkyCD.UI.Localization;
using SkyCD.UI.Controls.Inputs;
using Xunit;

namespace SkyCD.UI.Tests;

public sealed class AdvancedCatalogFindFieldLabelTests
{
    [AvaloniaTheory]
    [InlineData("en", "Size (bytes)", "Full path")]
    [InlineData("lt", "Dydis (baitais)", "Visas kelias")]
    public void FilterAndSortDisplayLocalizedLabelsWhileKeepingTheirIdentifiers(
        string language, string fieldLabel, string sortLabel)
    {
        var localization = LocalizationService.Current;
        var originalServiceCulture = localization.CurrentCulture;
        var originalCulture = CultureInfo.CurrentCulture;
        var originalUiCulture = CultureInfo.CurrentUICulture;
        var originalDefaultCulture = CultureInfo.DefaultThreadCurrentCulture;
        var originalDefaultUiCulture = CultureInfo.DefaultThreadCurrentUICulture;
        try
        {
            localization.SetCulture(CultureInfo.GetCultureInfo(language));
            using var viewModel = new AdvancedCatalogFindDialogViewModel { SelectedSortKey = AdvancedFindSortKey.FullPath };
            viewModel.AddFilterCommand.Execute(null);
            var row = Assert.Single(viewModel.Filters);
            row.SelectedField = AdvancedCatalogField.SizeBytes;

            var window = new AdvancedCatalogFindWindow { DataContext = viewModel };
            window.Show();
            try
            {
                Dispatcher.UIThread.RunJobs();

                var selectors = window.GetVisualDescendants().OfType<LabeledSelect>().ToArray();
                var field = Assert.Single(selectors, selector => selector.SelectedValue is AdvancedCatalogField);
                var sort = Assert.Single(selectors, selector => selector.SelectedValue is AdvancedFindSortKey);
                Assert.Equal(AdvancedCatalogField.SizeBytes, field.SelectedValue);
                Assert.Equal(AdvancedFindSortKey.FullPath, sort.SelectedValue);
                Assert.Contains(field.GetVisualDescendants().OfType<TextBlock>(), label => label.Text == fieldLabel);
                Assert.Contains(sort.GetVisualDescendants().OfType<TextBlock>(), label => label.Text == sortLabel);
            }
            finally
            {
                window.Close();
            }
        }
        finally
        {
            localization.SetCulture(originalServiceCulture);
            CultureInfo.CurrentCulture = originalCulture;
            CultureInfo.CurrentUICulture = originalUiCulture;
            CultureInfo.DefaultThreadCurrentCulture = originalDefaultCulture;
            CultureInfo.DefaultThreadCurrentUICulture = originalDefaultUiCulture;
        }
    }
}
