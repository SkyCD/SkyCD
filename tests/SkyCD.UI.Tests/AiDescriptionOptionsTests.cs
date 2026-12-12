using System;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Layout;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SkyCD.App.Views;
using SkyCD.Presentation.ViewModels;
using SkyCD.UI.Controls.Inputs;
using Xunit;

namespace SkyCD.UI.Tests;

public sealed class AiDescriptionOptionsTests
{
    [AvaloniaFact]
    public void AiDescriptionRows_UseTheSharedLabelWidth()
    {
        using var viewModel = new OptionsDialogViewModel(["English"]);
        viewModel.SetAiDescriptionAvailable(true);
        viewModel.SetAiDescriptionImplementations(
            [new("acp", "ACP"), new("provider", "AI provider")], "acp");
        viewModel.SelectedTabIndex = viewModel.SettingCategories.ToList()
            .FindIndex(category => category.Id == "ai-description");
        var window = new OptionsWindow { DataContext = viewModel, Width = 900, Height = 700 };
        window.Show();
        viewModel.SelectedTabIndex = viewModel.SettingCategories.ToList()
            .FindIndex(category => category.Id == "ai-description");
        Dispatcher.UIThread.RunJobs();

        try
        {
            Assert.True(viewModel.ShowAiDescriptionSection);
            var scope = window.GetVisualDescendants().OfType<ScrollViewer>()
                .Single(scroll => scroll.Name == "AiDescriptionSettingsScrollViewer");
            var widths = SettingsRowLabelWidths(scope);
            Assert.True(widths.Length >= 2, $"Expected the description settings rows, found {widths.Length}.");
            Assert.All(widths, width => Assert.InRange(width, 187.5, 188.5));
            Assert.Single(widths.Distinct().ToArray());
        }
        finally
        {
            window.Close();
            viewModel.Dispose();
        }
    }

    [Fact]
    public void OptionsWindow_NoLongerHostsTheProviderSection()
    {
        var markup = File.ReadAllText(FindRepoFile("src", "SkyCD.App", "Views", "OptionsWindow.axaml"));

        Assert.DoesNotContain("ShowAiProviderSection", markup, StringComparison.Ordinal);
        Assert.DoesNotContain("AiProviderSettings}", markup, StringComparison.Ordinal);
    }

    private static double[] SettingsRowLabelWidths(Visual scope) =>
        scope.GetVisualDescendants().OfType<Grid>()
            .Where(grid => grid.IsEffectivelyVisible
                && !grid.GetVisualAncestors().OfType<LabeledSelect>().Any()
                && grid.ColumnDefinitions.Count >= 2
                && grid.GetVisualChildren().FirstOrDefault() is TextBlock label
                && label.VerticalAlignment == VerticalAlignment.Center)
            .Select(grid => grid.ColumnDefinitions[0].ActualWidth)
            .ToArray();

    private static string FindRepoFile(params string[] parts)
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current is not null)
        {
            var candidate = Path.Combine([current.FullName, .. parts]);
            if (File.Exists(candidate))
            {
                return candidate;
            }

            current = current.Parent;
        }

        throw new FileNotFoundException($"File '{Path.Combine(parts)}' was not found.");
    }
}
