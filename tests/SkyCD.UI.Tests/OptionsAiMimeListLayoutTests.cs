using System;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SkyCD.App.Views;
using SkyCD.Documents;
using SkyCD.Presentation.ViewModels;
using SkyCD.TestSupport;
using SkyCD.UI.Controls.Grids;
using Xunit;

namespace SkyCD.UI.Tests;

/// <summary>Issue #818: the Excluded MIME types list fills the AI description page instead of a fixed 150 px box.</summary>
public sealed class OptionsAiMimeListLayoutTests : IDisposable
{
    private readonly AppDataSandbox sandbox = new();

    public void Dispose() => sandbox.Dispose();

    [AvaloniaFact]
    public void AiMimeListBorder_GrowsWithThePageAndScrollsInternally()
    {
        var viewModel = new OptionsDialogViewModel(["English"]);
        viewModel.SetAiDescriptionAvailable(true);
        viewModel.SelectedTabIndex = viewModel.SettingCategories.ToList()
            .FindIndex(category => category.Id == "ai-description");
        Dispatcher.UIThread.RunJobs();
        Assert.True(viewModel.ShowAiDescriptionSection);

        var window = new OptionsWindow { DataContext = viewModel };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        try
        {
            var grid = window.GetVisualDescendants().OfType<SkyGrid>()
                .Single(control => ReferenceEquals(control.ItemsSource, viewModel.AiScanExclusions));

            Assert.True(double.IsNaN(grid.Height));
            Assert.Equal(ScrollBarVisibility.Auto, ScrollViewer.GetVerticalScrollBarVisibility(grid));

            var smallHeight = grid.Bounds.Height;
            Assert.True(smallHeight > 0);

            var listRow = (Grid)grid.Parent!;
            listRow.RowDefinitions[1].Height = new GridLength(listRow.Bounds.Height + 200);
            window.Height += 200;
            Dispatcher.UIThread.RunJobs();

            Assert.True(grid.Bounds.Height > smallHeight,
                $"Expected the MIME list to grow ({smallHeight} -> {grid.Bounds.Height}).");
        }
        finally
        {
            window.Close();
        }
    }
}
