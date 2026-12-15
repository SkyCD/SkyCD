using SkyCD.Presentation.Localization;
using System;
using System.IO;
using SkyCD.App.Views;
using SkyCD.SDK.Capabilities.FileFormats;
using SkyCD.SDK.Capabilities.Ui;
using SkyCD.UI.Localization;
using Xunit;

namespace SkyCD.App.Tests;

public class SaveCatalogAsUiContractTests
{
    [Fact]
    public void MainWindow_DataContextSubscription_WiresSaveCatalogAsRequestedExactlyOnce()
    {
        var codeBehind = ReadRepoFile("src", "SkyCD.App", "Views", "Shell", "MainWindow.axaml.cs");

        Assert.Equal(
            1,
            CountOccurrences(
                codeBehind,
                "subscribedViewModel.SaveCatalogAsRequested += OnSaveCatalogAsRequested;"));
        Assert.Equal(
            1,
            CountOccurrences(
                codeBehind,
                "subscribedViewModel.SaveCatalogAsRequested -= OnSaveCatalogAsRequested;"));
    }

    [Fact]
    public void SaveAsPresentsCompatibilityAdvisoriesAsWarnings()
    {
        const string format = "Fixture format";
        var localization = LocalizationService.Current;
        var request = MainWindow.BuildSaveDataLossQuestion(new CatalogSavePreview(format,
        [
            new(FileFormatDataLossCategories.Entries, "propertyNameOlderReaderCompatibility", 2),
            new(FileFormatDataLossCategories.Entries, "propertyNameOlderReaderCompatibilityUnchecked", 3)
        ]));

        Assert.Equal(localization.Get(AppUiKeys.SaveWarningTitle), request.Title);
        Assert.Equal(localization.Format(AppUiKeys.FormatWarningIntro, format), request.Question);
        Assert.Equal(QuestionButtons.SaveAnywayCancel, request.Buttons);
        Assert.NotNull(request.Details);
        Assert.Equal(2, request.Details.Count);
    }

    private static int CountOccurrences(string text, string needle)
    {
        var count = 0;
        var index = 0;
        while ((index = text.IndexOf(needle, index, StringComparison.Ordinal)) >= 0)
        {
            count++;
            index += needle.Length;
        }

        return count;
    }

    private static string ReadRepoFile(params string[] parts)
    {
        var root = FindRepoRoot();
        var fullPath = Path.Combine([root, .. parts]);
        return File.ReadAllText(fullPath);
    }

    private static string FindRepoRoot()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current is not null)
        {
            if (File.Exists(Path.Combine(current.FullName, "SkyCD.slnx")))
            {
                return current.FullName;
            }

            current = current.Parent;
        }

        throw new InvalidOperationException("Could not locate repository root.");
    }
}