using SkyCD.Core.Media;
using System.Globalization;
using System.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Media;
using Avalonia.Layout;
using SkyCD.Documents;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SkyCD.App.Views;
using SkyCD.Presentation.ViewModels;
using SkyCD.UI.Controls.Grids;
using SkyCD.UI.Localization;
using IconPacks.Avalonia;
using IconPacks.Avalonia.Lucide;
using Xunit;

namespace SkyCD.UI.Tests;

public sealed class OptionsGridTests
{
    [AvaloniaTheory]
    [InlineData("mime-types")]
    [InlineData("required-fields")]
    [InlineData("custom-properties")]
    [InlineData("scan-rules")]
    public void RuleRowRemoveIsLocalizedAndRemovesTheFocusedRowWithTheKeyboard(string category)
    {
        using var model = new OptionsDialogViewModel(["English"]);
        model.SetMimeTypes(new MimeTypeRegistry());
        model.MimeTypeFilter = "image/jpeg";
        model.AddRequiredFieldRuleCommand.Execute(null);
        model.AddCustomPropertyCommand.Execute(null);
        model.AddScanExclusionRuleCommand.Execute(null);
        model.RestoreSettingCategory(category);

        var previousCulture = LocalizationService.Current.CurrentCulture;
        var window = new OptionsWindow { DataContext = model };
        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            var table = Assert.Single(window.GetVisualDescendants().OfType<SkyGrid>(), grid => grid.IsEffectivelyVisible);
            var row = table.GetRealizedContainers().OfType<ListBoxItem>().First();
            var remove = Assert.Single(row.GetVisualDescendants().OfType<Button>(),
                button => ReferenceEquals(row.DataContext, button.CommandParameter));
            Assert.Same(row.DataContext, remove.CommandParameter);
            Assert.Equal(PackIconLucideKind.Trash2, Assert.IsType<PackIconControl>(remove.Content).Kind);

            LocalizationService.Current.SetCulture(CultureInfo.GetCultureInfo("en"));
            var englishName = AutomationProperties.GetName(remove);
            LocalizationService.Current.SetCulture(CultureInfo.GetCultureInfo("lt"));
            Dispatcher.UIThread.RunJobs();
            var localizedName = AutomationProperties.GetName(remove);
            Assert.False(string.IsNullOrWhiteSpace(localizedName));
            Assert.NotEqual(englishName, localizedName);
            Assert.Equal(localizedName, ToolTip.GetTip(remove));

            var target = remove.CommandParameter;
            Assert.True(remove.Focus());
            window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
            window.KeyReleaseQwerty(PhysicalKey.Space, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();

            Assert.DoesNotContain(target, table.ItemsSource!.Cast<object>());
        }
        finally
        {
            window.Close();
            LocalizationService.Current.SetCulture(previousCulture);
        }
    }

    [AvaloniaTheory]
    [InlineData(1.0)]
    [InlineData(1.5)]
    [InlineData(2.0)]
    public void HeaderStaysAlignedWithScrolledRows(double scaling)
    {
        using var model = new OptionsDialogViewModel(["English"]);
        model.SetMimeTypes(new MimeTypeRegistry());
        model.RestoreSettingCategory("mime-types");
        var window = new OptionsWindow { DataContext = model };
        window.Show();
        try
        {
            window.SetRenderScaling(scaling);
            Dispatcher.UIThread.RunJobs();

            var table = Assert.Single(window.GetVisualDescendants().OfType<SkyGrid>(), x => x.IsEffectivelyVisible);
            var header = Assert.IsType<Grid>(table.Header);
            var secondHeading = Assert.IsType<Border>(header.Children[1]);
            Assert.Equal(FontWeight.SemiBold, Assert.IsType<TextBlock>(secondHeading.Child).FontWeight);
            var headerOrigin = header.TranslatePoint(default, table);

            var scroll = Assert.IsAssignableFrom<ScrollViewer>(table.Scroll);
            Assert.True(scroll.Extent.Height > scroll.Viewport.Height);
            scroll.Offset = new Vector(0, 120);
            Dispatcher.UIThread.RunJobs();

            var row = table.GetRealizedContainers().OfType<ListBoxItem>().First();
            var cells = Assert.Single(row.GetVisualDescendants().OfType<Grid>());
            Assert.Equal(new Thickness(0, 0, 1, 1), Assert.IsType<Border>(cells.Children[0]).BorderThickness);
            Assert.Equal(headerOrigin, header.TranslatePoint(default, table));
            Assert.Equal(secondHeading.TranslatePoint(default, table)!.Value.X,
                cells.Children[1].TranslatePoint(default, table)!.Value.X, precision: 1);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaTheory]
    [InlineData("details-columns")]
    [InlineData("scan-rules")]
    public void GridCheckBoxesAreCenteredInTheirOwnCells(string category)
    {
        using var model = new OptionsDialogViewModel(["English"]);
        model.SetScanExclusionRules(WellKnownScanExclusions.GetDefaultExclusionRules());
        model.RestoreSettingCategory(category);

        var window = new OptionsWindow { DataContext = model };
        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            var table = Assert.Single(window.GetVisualDescendants().OfType<SkyGrid>(), x => x.IsEffectivelyVisible);
            var row = table.GetRealizedContainers().OfType<ListBoxItem>().First();
            var check = Assert.Single(row.GetVisualDescendants().OfType<CheckBox>());
            var cell = Assert.IsType<Border>(check.GetVisualParent());
            Assert.Null(check.Content);
            Assert.Equal(HorizontalAlignment.Center, check.HorizontalAlignment);
            Assert.Equal(VerticalAlignment.Center, check.VerticalAlignment);
            var center = check.TranslatePoint(new Point(check.Bounds.Width / 2, check.Bounds.Height / 2), cell)!.Value;
            Assert.InRange(center.X, cell.Bounds.Width / 2 - 1.5, cell.Bounds.Width / 2 + 1.5);
            Assert.InRange(center.Y, cell.Bounds.Height / 2 - 1.5, cell.Bounds.Height / 2 + 1.5);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void FocusingAnEditableCellSelectsItsRowAndTypingUpdatesTheModel()
    {
        using var model = new OptionsDialogViewModel(["English"]);
        model.AddCustomPropertyCommand.Execute(null);
        model.AddCustomPropertyCommand.Execute(null);
        var first = model.CustomProperties[0];
        first.Name = "Owner";
        model.RestoreSettingCategory("custom-properties");

        var window = new OptionsWindow { DataContext = model };
        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            var table = Assert.Single(window.GetVisualDescendants().OfType<SkyGrid>(), x => x.IsEffectivelyVisible);
            Assert.NotSame(first, table.SelectedItem);
            var editor = Assert.Single(table.GetVisualDescendants().OfType<TextBox>(), box => box.Text == "Owner");
            Assert.True(editor.Focus());
            editor.SelectAll();
            window.KeyTextInput("Custodian");
            Dispatcher.UIThread.RunJobs();

            Assert.Same(first, table.SelectedItem);
            Assert.Same(first, model.SelectedCustomProperty);
            Assert.Equal("Custodian", first.Name);
        }
        finally
        {
            window.Close();
        }
    }
}
