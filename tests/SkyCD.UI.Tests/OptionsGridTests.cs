using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Layout;
using Avalonia.Automation;
using SkyCD.Documents;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SkyCD.App.Views;
using SkyCD.Presentation.MediaCache;
using SkyCD.Presentation.ViewModels;
using SkyCD.UI.Controls.Grids;
using Xunit;

namespace SkyCD.UI.Tests;

public sealed class OptionsGridTests
{
    [AvaloniaTheory]
    [InlineData(1.0)]
    [InlineData(1.5)]
    [InlineData(2.0)]
    public void HeaderStaysAlignedWithScrolledRows(double scaling)
    {
        using var model = new OptionsDialogViewModel(["English"]);
        model.SetMimeTypes(new MimeTypeRegistry());
        model.RestoreSettingCategory("mime-types", 0);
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
    [InlineData("mcp-tools")]
    [InlineData("scan-rules")]
    public void GridCheckBoxesAreCenteredInTheirOwnCells(string category)
    {
        using var model = new OptionsDialogViewModel(["English"]);
        model.SetMcpTools([("skycd.open", "open", "Open a catalog.")], null);
        model.SetScanExclusionRules(WellKnownScanExclusions.GetDefaultExclusionRules());
        model.RestoreSettingCategory(category, 0);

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
            if (category == "mcp-tools")
            {
                Assert.Equal("skycd.open", AutomationProperties.GetName(check));
            }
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
        model.RestoreSettingCategory("custom-properties", 0);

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
