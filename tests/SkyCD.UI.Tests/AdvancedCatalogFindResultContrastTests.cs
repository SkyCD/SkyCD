using System.Linq;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SkyCD.App.Views;
using SkyCD.Documents;
using SkyCD.Documents.Enum;
using SkyCD.Presentation.ViewModels;
using Xunit;

namespace SkyCD.UI.Tests;

public sealed class AdvancedCatalogFindResultContrastTests
{
    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void ResultRowsExposeTheirPathAndUseConsistentForeground(bool darkTheme)
    {
        var selected = MakeResult("Selected.txt");
        var unselected = MakeResult("Other.txt");
        using var viewModel = new AdvancedCatalogFindDialogViewModel
        {
            Results = [selected, unselected],
            SelectedResult = selected
        };
        var theme = darkTheme ? ThemeVariant.Dark : ThemeVariant.Light;
        var window = new AdvancedCatalogFindWindow { DataContext = viewModel, RequestedThemeVariant = theme };
        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();

            Assert.Equal(theme, window.ActualThemeVariant);
            var results = Assert.IsType<ListBox>(window.FindControl<ListBox>("ResultsList"));
            AssertDetailForeground(results, 0, selected, isSelected: true);
            AssertDetailForeground(results, 1, unselected, isSelected: false);
        }
        finally
        {
            window.Close();
        }
    }

    private static CatalogFindResult MakeResult(string name) =>
        new(new CatalogDocument { Id = name, Name = name, Type = CatalogDocumentType.File, Status = "Archived" },
            $"/sample/{name}", string.Empty);

    private static void AssertDetailForeground(ListBox results, int index, CatalogFindResult result, bool isSelected)
    {
        var row = Assert.IsType<ListBoxItem>(results.ContainerFromIndex(index));
        Assert.Equal(result.FullPath, ControlAutomationPeer.CreatePeerForElement(row).GetName());
        Assert.Equal(isSelected, row.IsSelected);
        var labels = row.GetVisualDescendants().OfType<TextBlock>().ToArray();
        var name = Assert.Single(labels, label => label.Text == result.Document.Name);
        var expected = Assert.IsAssignableFrom<ISolidColorBrush>(name.Foreground);

        foreach (var text in new[] { result.FullPath, result.Document.DisplayType, result.Document.Status })
        {
            var detail = Assert.Single(labels, label => label.Text == text);
            var brush = Assert.IsAssignableFrom<ISolidColorBrush>(detail.Foreground);
            Assert.Equal(expected.Color, brush.Color);
            Assert.Equal(expected.Opacity, brush.Opacity);
        }
    }
}
