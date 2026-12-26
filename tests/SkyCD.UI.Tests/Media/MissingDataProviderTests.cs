using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Core.Catalog.Persistence;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DryIoc;
using SkyCD.App.Views;
using SkyCD.Database.CouchbaseLite;
using SkyCD.Core.DependencyInjection;
using SkyCD.Documents;
using SkyCD.Documents.Enum;
using SkyCD.Documents.Repository;
using SkyCD.Plugin.Host.Media;
using SkyCD.Presentation.MediaCache;
using SkyCD.SDK.Scanning.Metadata.Gathering;
using SkyCD.SDK.Scanning.Metadata.Suggestions;
using SkyCD.TestSupport;
using SkyCD.UI.Controls.Inputs;
using Xunit;

namespace SkyCD.UI.Tests;

public sealed class MissingDataProviderTests
{
    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    [InlineData(null)]
    public async Task Wizard_ConfirmsMatchesAndPersistsEachProviderIndependently(bool? anime)
    {
        using var sandbox = new AppDataSandbox();
        using var container = new Container();
        new CouchbaseServiceRegistrator().RegisterServices(container);
        var catalog = (CatalogDocumentRepository)container.Resolve<RepositoryManager>().For<CatalogDocument>();
        var file = new CatalogDocument { Id = "provider-test", Name = "Cowboy Bebop.mkv", Type = CatalogDocumentType.File };
        file.Properties["Title"] = "Cowboy Bebop";
        file.Properties["Year"] = "1998";
        file.Properties["Type"] = "Series";
        file.Properties["OriginalLanguage"] = "Japanese";
        if (anime.HasValue) file.Properties["IsAnime"] = anime.Value;
        catalog.Save(file.Id, file);

        var imdb = new SuggestionProvider("imdb", "ImdbId", false, [new("1234567", "Cowboy Bebop", "1998", true)]);
        var aniDb = new SuggestionProvider("anidb", "AniDbId", true, [new("23", "Cowboy Bebop", "TV", true, CanApplyAutomatically: true)]);
        var ann = new SuggestionProvider("ann", "AnimeNewsNetworkId", true,
            [new("12", "Cowboy Bebop", "1998 TV", true), new("13", "Cowboy Bebop", "2001 film", true)]);
        var sources = new MediaExtensionManager([
            new("imdb", "1", imdb), new("anidb", "1", aniDb), new("ann", "1", ann)
        ]);

        var window = new MissingDataWindow([file], new MissingDataEditor(catalog), null, sources: sources)
        {
            Width = 480,
            Height = 360
        };
        window.Show();
        try
        {
            var next = window.FindControl<Button>("NextButton")!;
            next.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await WaitForNextAsync(next);
            var entry = catalog.Get(file.Id)!;
            Assert.False(entry.Properties.ContainsKey("ImdbId"));
            Assert.False(entry.Properties.ContainsKey("AnimeNewsNetworkId"));
            Assert.Equal(anime == true, entry.Properties.ContainsKey("AniDbId"));
            Assert.Equal(file.Name, imdb.FileName);
            Assert.NotNull(imdb.Properties);
            Assert.Equal("Cowboy Bebop", imdb.Properties["Title"]);
            Assert.Equal("1998", imdb.Properties["Year"]);
            Assert.Equal("Series", imdb.Properties["Type"]);
            Assert.Equal("Japanese", imdb.Properties["OriginalLanguage"]);
            Assert.Equal(anime?.ToString(), imdb.Properties.GetValueOrDefault("IsAnime"));
            Assert.NotNull(aniDb.Properties);
            Assert.NotNull(ann.Properties);
            if (anime == true)
                Assert.Equal("23", aniDb.FetchedId);

            next.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            var pickers = window.GetVisualDescendants().OfType<LabeledSelect>().ToArray();
            Assert.Equal(anime == true ? 2 : 1, pickers.Length);
            Assert.All(pickers, picker =>
            {
                Assert.Null(picker.SelectedValue);
                Assert.True(picker.Bounds.Width > 0);
                Assert.True(picker.TranslatePoint(new(picker.Bounds.Width, 0), window)!.Value.X <= window.Width);
            });
            if (anime == true)
            {
                var picker = pickers.Single(picker => picker.Options!.Count() == 2);
                picker.SelectedValue = picker.Options!.ElementAt(1).Value;
            }
            else if (anime is null)
            {
                window.GetVisualDescendants().OfType<LabeledTextBox>()
                    .Single(input => input.Label?.Contains("Anime News Network ID") == true).Text = "14";
            }

            var imdbPicker = pickers.Single(picker => picker.Options!.Count() == 1);
            imdbPicker.SelectedValue = imdbPicker.Options!.Single().Value;
            next.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await WaitForNextAsync(next);

            entry = catalog.Get(file.Id)!;
            Assert.Equal("1234567", entry.Properties["ImdbId"]);
            Assert.Equal("1234567", imdb.FetchedId);
            Assert.Equal(anime == true ? "23" : null, entry.Properties.GetValueOrDefault("AniDbId"));
            var expectedAnnId = anime == true ? "13" : anime is null ? "14" : null;
            Assert.Equal(expectedAnnId, entry.Properties.GetValueOrDefault("AnimeNewsNetworkId"));
            Assert.Equal(expectedAnnId, ann.FetchedId);
        }
        finally
        {
            window.Close();
        }
    }

    private static async Task WaitForNextAsync(Button next)
    {
        for (var attempt = 0; attempt < 100 && !next.IsEnabled; attempt++)
            await Task.Delay(20);

        Assert.True(next.IsEnabled);
    }

    private sealed class SuggestionProvider(string sourceId, string property, bool animeOnly,
        IReadOnlyList<MetadataSuggestion> candidates) : IMetadataSuggestionsCapability
    {
        public string SourceId => sourceId;
        public string DisplayName => sourceId == "ann" ? "Anime News Network" : sourceId;
        public string ProviderIdProperty => property;
        public string? FileName { get; private set; }
        public IReadOnlyDictionary<string, string>? Properties { get; private set; }
        public string? FetchedId { get; private set; }

        public Task<IReadOnlyList<MetadataSuggestion>> SuggestAsync(string fileName,
            IReadOnlyDictionary<string, string> properties, CancellationToken cancellationToken)
        {
            FileName = fileName;
            Properties = properties;
            return Task.FromResult(animeOnly && properties.GetValueOrDefault("IsAnime") != "True"
                ? [] : candidates);
        }

        public Task<MetadataGatheringResult> GatherAsync(MetadataGatheringInput input, IDictionary<string, object> properties,
            CancellationToken cancellationToken)
        {
            FetchedId = Assert.IsType<string>(properties[property]);
            properties["Title"] = "Cowboy Bebop";
            return Task.FromResult(MetadataGatheringResult.Success(SourceId));
        }
    }
}
