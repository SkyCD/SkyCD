using SkyCD.Presentation.Localization;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SkyCD.App.Views;
using SkyCD.Documents;
using SkyCD.Documents.Collections;
using SkyCD.Documents.Repository;
using SkyCD.Plugin.Host.Media;
using SkyCD.Presentation.MediaCache;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Capabilities.Media;
using KnownPropertyKeys = SkyCD.SDK.Properties.KnownPropertyKeys;
using SkyCD.TestSupport;
using SkyCD.UI.Controls.Properties;
using SkyCD.UI.Localization;
using Xunit;

namespace SkyCD.UI.Tests;

/// <summary>
/// Issue #934: the description is one row in the Properties list carrying its source annotation and actions,
/// and no longer renders as a block under the comments editor on the General tab.
/// </summary>
public class PropertiesWindowDescriptionRowTests
{
    [AvaloniaFact]
    public void PropertiesList_RendersTheIconInsteadOfItsStoredText()
    {
        const string storedIcon = "data:image/png;base64,stored-icon";
        var (window, viewModel, list) = ShowProperties(new PropertiesCollection { ["Icon"] = storedIcon });
        try
        {
            var iconRow = Assert.Single(viewModel.InfoRows, row => row.IsIconRow);
            Assert.Equal(viewModel.IconHeader, iconRow.Key);
            Assert.DoesNotContain(storedIcon, RowTexts(list, viewModel.IconHeader));
            Assert.Contains(list.GetVisualDescendants().OfType<Image>(),
                image => image.IsEffectivelyVisible && image.Source is not null);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaTheory]
    [InlineData(1.0)]
    [InlineData(1.5)]
    [InlineData(2.0)]
    public void PropertiesList_ShowsTheStoredDescriptionAndKeepsDialogActionsVisible(double scaling)
    {
        const string description = "Imported description for a catalog entry with a longer text value.";
        var (window, viewModel, list) = ShowProperties(
            new PropertiesCollection { ["Description"] = description, ["Size"] = 1536 });
        try
        {
            window.SetRenderScaling(scaling);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(scaling, window.RenderScaling);

            var descriptionRow = Assert.Single(GetRows(list), row => row.IsDescriptionRow);
            Assert.Same(GetRows(list)[0], descriptionRow);
            Assert.Equal(viewModel.DescriptionHeader, descriptionRow.Key);
            Assert.Equal(description, descriptionRow.Value);

            var texts = RowTexts(list, viewModel.DescriptionHeader);
            Assert.Contains(description, texts);
            Assert.Contains(LocalizationService.Current.Get(AppUiKeys.DescriptionCatalogSource), texts);

            // Without a provider the row offers no AI generation, and Copy stays available for the stored text.
            Assert.DoesNotContain(texts, text => text == LocalizationService.Current.Get(AppUiKeys.Generate));
            Assert.Contains(window.GetVisualDescendants().OfType<Button>(),
                button => button.IsEffectivelyVisible && Equals(button.Command, viewModel.Description!.CopyCommand));

            var actions = window.GetVisualDescendants().OfType<Button>()
                .Where(button => button.IsEffectivelyVisible && (button.IsDefault || button.IsCancel)).ToArray();
            Assert.Equal(2, actions.Length);
            foreach (var button in actions)
            {
                var topLeft = button.TranslatePoint(default, window)!.Value;
                var bottomRight = button.TranslatePoint(new Point(button.Bounds.Width, button.Bounds.Height), window)!.Value;
                Assert.InRange(topLeft.X, 0, bottomRight.X);
                Assert.InRange(topLeft.Y, 0, bottomRight.Y);
                Assert.InRange(bottomRight.X, topLeft.X, window.ClientSize.Width);
                Assert.InRange(bottomRight.Y, topLeft.Y, window.ClientSize.Height);
            }
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void GeneralTab_NoLongerShowsTheDescriptionBlock()
    {
        var (window, viewModel, _) = ShowProperties(
            new PropertiesCollection { ["Description"] = "Imported description" });
        try
        {
            var tabs = Assert.Single(window.GetVisualDescendants().OfType<TabControl>());
            tabs.SelectedItem = tabs.Items[0];
            Dispatcher.UIThread.RunJobs();

            Assert.True(viewModel.HasDescription);
            Assert.NotNull(window.FindControl<Grid>("RatingRow"));
            Assert.DoesNotContain(VisibleTexts(window), text => text == "Imported description");
            Assert.DoesNotContain(VisibleTexts(window), text => text == viewModel.Description!.SourceText);
            Assert.DoesNotContain(window.GetVisualDescendants().OfType<Button>(),
                button => button.IsEffectivelyVisible && Equals(button.Command, viewModel.Description!.CopyCommand));
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void DescriptionRow_FollowsTheProviderAttachedAfterTheDialogOpened()
    {
        var (window, viewModel, list) = ShowProperties(new PropertiesCollection { ["Size"] = 1536 });
        try
        {
            // Opening the dialog without a provider shows no description row or actions.
            Assert.DoesNotContain(GetRows(list), row => row.IsDescriptionRow);
            Assert.Null(viewModel.Description);

            viewModel.Description = new DescriptionViewModel(
                "Stored text from a later read", metadata: null, "item");
            Dispatcher.UIThread.RunJobs();

            // The control rebuilds from the view model’s rows; the row appears once, first, with its value.
            var descriptionRow = Assert.Single(GetRows(list), row => row.IsDescriptionRow);
            Assert.Same(GetRows(list)[0], descriptionRow);
            Assert.Equal("Stored text from a later read", descriptionRow.Value);
            Assert.Contains("Stored text from a later read",
                RowTexts(list, viewModel.DescriptionHeader));
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task DescriptionActionsFitThePropertiesWindowWithLocalizedLabels()
    {
        var previousCulture = LocalizationService.Current.CurrentCulture;
        using var workspace = new TestWorkspace();
        using var database = new Couchbase.Lite.Database("description",
            new Couchbase.Lite.DatabaseConfiguration { Directory = workspace.Root });
        var collection = database.GetDefaultCollection();
        var repository = new CatalogDocumentRepository();
        repository.Initialize(typeof(CatalogDocument), collection.Name, collection);
        var entry = new CatalogDocument { Id = "item", Name = "pavyzdys.txt" };
        repository.Save(entry.Id, entry);
        using var store = new InMemoryMediaCacheStore();
        var workflow = new CatalogMetadataWorkflow(repository, store,
            new MediaExtensionManager([new MediaProvider("test-provider", "1", new DescriptionGatherer())]));

        LocalizationService.Current.SetCulture(CultureInfo.GetCultureInfo("lt"));
        try
        {
            var (window, viewModel, list) = ShowProperties(new PropertiesCollection());
            try
            {
                viewModel.InitializeDescription(workflow, entry.Id);
                Dispatcher.UIThread.RunJobs();

                var description = Assert.IsType<DescriptionViewModel>(viewModel.Description);
                Assert.Contains(list.GetVisualDescendants().OfType<Button>(), button =>
                    button.IsEffectivelyVisible && button.IsEnabled && Equals(button.Command, description.GenerateCommand));

                await description.GenerateCommand.ExecuteAsync(null);
                Dispatcher.UIThread.RunJobs();

                Assert.Equal("Pavyzdinis sugeneruotas aprašymas.", description.DescriptionText);
                var actions = list.GetVisualDescendants().OfType<Button>().Where(button => button.IsEffectivelyVisible &&
                    (Equals(button.Command, description.GenerateCommand) || Equals(button.Command, description.CopyCommand) ||
                     Equals(button.Command, description.ClearCommand))).ToArray();
                Assert.Equal(3, actions.Length);
                Assert.All(actions, button =>
                {
                    var point = button.TranslatePoint(new Point(button.Bounds.Width, 0), window);
                    Assert.NotNull(point);
                    Assert.InRange(point.Value.X, 0, window.Bounds.Width);
                });
            }
            finally
            {
                window.Close();
            }
        }
        finally
        {
            LocalizationService.Current.SetCulture(previousCulture);
        }
    }

    private sealed class DescriptionGatherer : IMetadataGatherer
    {
        public string SourceId => "description";
        public string DisplayName => "Description";
        public bool IsOptIn => true;
        public IReadOnlyList<string> OutputPropertyKeys => [KnownPropertyKeys.Description];

        public Task<MetadataGatheringResult> GatherAsync(MetadataTarget target, IDictionary<string, object> properties,
            CancellationToken cancellationToken)
        {
            properties[KnownPropertyKeys.Description] = "Pavyzdinis sugeneruotas aprašymas.";
            return Task.FromResult(MetadataGatheringResult.Success(SourceId));
        }
    }

    [AvaloniaFact]
    public async Task CapturedValue_DoubleClickCopiesAndShowsConfirmation()
    {
        const string hash = "0123456789abcdef";
        var (window, _, list) = ShowProperties(new PropertiesCollection { ["SHA-256"] = hash });
        try
        {
            list.Rows = new[] { new PropertiesRow("SHA-256", hash, IsCopyable: true) };
            Dispatcher.UIThread.RunJobs();

            var value = Assert.Single(list.GetVisualDescendants().OfType<TextBlock>(),
                text => text.IsEffectivelyVisible && text.Text == hash);
            var cell = Assert.IsType<Border>(value.GetVisualParent());
            var point = value.TranslatePoint(new Point(4, value.Bounds.Height / 2), window)!.Value;
            var clipboard = Assert.IsAssignableFrom<IClipboard>(window.Clipboard);
            var previous = await clipboard.TryGetTextAsync();
            try
            {
                await clipboard.SetTextAsync(string.Empty);

                window.MouseDown(point, MouseButton.Left);
                window.MouseUp(point, MouseButton.Left);
                Assert.NotEqual(hash, await clipboard.TryGetTextAsync());

                window.MouseDown(point, MouseButton.Left);
                window.MouseUp(point, MouseButton.Left);
                Dispatcher.UIThread.RunJobs();

                Assert.Equal(hash, await clipboard.TryGetTextAsync());
                var tip = Assert.IsType<ToolTip>(ToolTip.GetTip(cell));
                Assert.Equal(LocalizationService.Current.Get(TextKeys.Copied2), tip.Content);
                Assert.True(ToolTip.GetIsOpen(cell));
            }
            finally
            {
                await clipboard.SetTextAsync(previous ?? string.Empty);
            }
        }
        finally
        {
            window.Close();
        }
    }

    private static IReadOnlyList<PropertiesRow> GetRows(PropertiesList list) =>
        Assert.IsAssignableFrom<IReadOnlyList<PropertiesRow>>(list.Rows);

    private static string[] RowTexts(PropertiesList list, string rowHeader)
    {
        var header = Assert.Single(list.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == rowHeader);
        var row = header.GetVisualAncestors().OfType<ListBoxItem>().First();
        return row.GetVisualDescendants().OfType<TextBlock>()
            .Where(text => text.IsEffectivelyVisible && !string.IsNullOrEmpty(text.Text))
            .Select(text => text.Text!)
            .ToArray();
    }

    private static string?[] VisibleTexts(Visual visual) =>
        visual.GetVisualDescendants().OfType<TextBlock>()
            .Where(text => text.IsEffectivelyVisible)
            .Select(text => text.Text)
            .ToArray();

    private static (PropertiesWindow Window, PropertiesDialogViewModel ViewModel, PropertiesList List) ShowProperties(
        PropertiesCollection source)
    {
        var viewModel = new PropertiesDialogViewModel("item", "item", "folder", string.Empty, source);
        var window = new PropertiesWindow { DataContext = viewModel, Width = 411, Height = 560 };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        var tabs = Assert.Single(window.GetVisualDescendants().OfType<TabControl>());
        tabs.SelectedItem = tabs.Items.OfType<TabItem>()
            .Single(tab => (string?)tab.Header == LocalizationService.Current.Get(AppUiKeys.Properties));
        Dispatcher.UIThread.RunJobs();

        var list = window.FindControl<PropertiesList>("InfoPropertiesList")
            ?? Assert.Single(window.GetVisualDescendants().OfType<PropertiesList>());
        return (window, viewModel, list);
    }
}
