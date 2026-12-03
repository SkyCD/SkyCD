using System;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SkyCD.App.Views;
using SkyCD.Presentation.ViewModels;
using Xunit;

namespace SkyCD.UI.Tests;

public sealed class DetailsRowContrastTests
{
    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void LoadedAssemblyRow_KeepsTextAndLinkReadable(bool dark)
    {
        var entry = new LoadedAssemblyEntry("Example", "1.2.3", "Example copyright", "https://example.com");
        var vm = new AboutDialogViewModel();
        vm.FilteredAssemblies.Clear();
        vm.FilteredAssemblies.Add(entry);
        vm.RestoreSelectedTab(AboutDialogViewModel.LoadedAssembliesTabKey);
        var window = new AboutWindow { DataContext = vm, RequestedThemeVariant = Theme(dark) };
        window.Show();
        try
        {
            AssertInteractionContrast(window, entry.Name, entry.Version, entry.Copyright, entry.RepositoryUrl);
        }
        finally
        {
            window.Close();
        }
    }

    internal static ThemeVariant Theme(bool dark) => dark ? ThemeVariant.Dark : ThemeVariant.Light;

    internal static void AssertInteractionContrast(Window window, params string[] labels)
    {
        Dispatcher.UIThread.RunJobs();
        var list = Assert.Single(window.GetVisualDescendants().OfType<ListBox>(),
            candidate => candidate.Classes.Contains("details-rows"));
        var row = Assert.IsType<ListBoxItem>(list.ContainerFromIndex(0));
        var presenter = Assert.IsType<ContentPresenter>(row.Presenter);
        var textBlocks = labels.Select(label => Assert.Single(row.GetVisualDescendants().OfType<TextBlock>(),
            text => text.Text == label && text.IsEffectivelyVisible)).ToArray();

        list.SelectedIndex = -1;
        Dispatcher.UIThread.RunJobs();
        var normal = BrushColor(presenter.Background);

        var point = row.TranslatePoint(new Point(row.Bounds.Width / 2, row.Bounds.Height / 2), window);
        Assert.NotNull(point);
        window.MouseMove(point.Value, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        Assert.True(row.IsPointerOver);
        var hover = AssertContrast();
        Assert.NotEqual(normal, hover);

        list.SelectedIndex = 0;
        Assert.True(row.Focus());
        Dispatcher.UIThread.RunJobs();
        Assert.True(row.IsSelected);
        var selectedHover = AssertContrast();
        Assert.NotEqual(hover, selectedHover);

        window.MouseMove(new Point(1, 1), RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        Assert.False(row.IsPointerOver);
        var selected = AssertContrast();
        Assert.NotEqual(normal, selected);
        Assert.NotEqual(hover, selected);

        Color AssertContrast()
        {
            var background = BrushColor(presenter.Background);
            Assert.Equal(byte.MaxValue, background.A);
            foreach (var text in textBlocks)
            {
                var foreground = BrushColor(text.Foreground);
                Assert.Equal(byte.MaxValue, foreground.A);
                Assert.Equal(1d, text.Opacity);
                var first = Luminance(foreground);
                var second = Luminance(background);
                var ratio = (Math.Max(first, second) + 0.05) / (Math.Min(first, second) + 0.05);
                Assert.True(ratio >= 4.5, $"\"{text.Text}\" has {ratio:F2}:1 contrast in {window.ActualThemeVariant}.");
            }

            return background;
        }
    }

    private static Color BrushColor(IBrush? brush) => Assert.IsAssignableFrom<ISolidColorBrush>(brush).Color;

    private static double Luminance(Color color)
    {
        static double Linearize(byte value)
        {
            var channel = value / 255d;
            return channel <= 0.04045 ? channel / 12.92 : Math.Pow((channel + 0.055) / 1.055, 2.4);
        }

        return 0.2126 * Linearize(color.R) + 0.7152 * Linearize(color.G) + 0.0722 * Linearize(color.B);
    }
}
