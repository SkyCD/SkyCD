using SkyCD.SDK.Properties;
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using System.Threading;
using SkyCD.Plugin.Feature.Translation.Contracts;
using SkyCD.Plugin.Feature.GenDesc.Exceptions;
using SkyCD.Plugin.Feature.GenDesc.Models;
using SkyCD.Plugin.Feature.GenDesc.Parsing;
using SkyCD.Plugin.Feature.GenDesc.Rendering;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.TestSupport;
using Xunit;

namespace SkyCD.Plugin.Feature.GenDesc.Tests;

public class GenDescRendererTests
{
    [Fact]
    public async Task TranslationSendsOnlyMarkedValuesAndNeverUsesThePreviewRenderer()
    {
        var template = Template("translator", TemplateInfo.DescriptionKind, "movie", "lt",
            body: "{{ Title }}\n{{ Plot | translate }}\n{{ translate Plot }}");
        var context = MovieContext(("Plot", "A short plot."));
        var provider = new RecordingTranslator();

        Assert.Contains("A short plot.", new GenDescRenderer(Store(template)).Render(context, template.Kind, "lt").Text);
        Assert.Empty(provider.Values);

        var result = await new GenDescRenderer(Store(template), provider).RenderAsync(context, template.Kind, "lt", null);
        Assert.Equal("Example Movie\nTrumpas siužetas.\nTrumpas siužetas.", result.Text);
        Assert.Equal("A short plot.", Assert.Single(provider.Values));
        Assert.Equal("lt", provider.Language);
        Assert.Equal("A short plot.", context.Properties["Plot"]);
    }

    [Fact]
    public async Task TranslationCanActivateABranchWithAdditionalInputs()
    {
        var template = Template("translator", TemplateInfo.DescriptionKind, "movie", "lt", body: """
            {{ localized_genre = Genre | translate }}
            {{ if localized_genre != Genre }}
            {{ localized_genre }}: {{ Plot | translate }}
            {{ end }}
            """);
        var context = MovieContext(("Genre", "Science Fiction"), ("Plot", "A short plot."));
        var provider = new RecordingTranslator();

        var result = await new GenDescRenderer(Store(template), provider).RenderAsync(context, template.Kind, "lt", null);

        Assert.Equal("Mokslinė fantastika: Trumpas siužetas.", result.Text.Trim());
        Assert.Equal(new[] { "Science Fiction", "A short plot." }, provider.Values);
    }

    [Fact]
    public async Task TranslationFailureKeepsTheOriginalProviderException()
    {
        var template = Template("translator", TemplateInfo.DescriptionKind, "movie", "lt",
            body: "{{ Plot | translate }}");
        var context = MovieContext(("Plot", "A short plot."));
        var providerFailure = new InvalidOperationException("Provider diagnostic detail.");
        var renderer = new GenDescRenderer(Store(template), new FailingTranslator(providerFailure));

        var failure = await Assert.ThrowsAsync<GenDescGenerationException>(() =>
            renderer.RenderAsync(context, template.Kind, "lt", null));

        Assert.Same(providerFailure, failure.InnerException);
        Assert.DoesNotContain(providerFailure.Message, failure.Message);
    }

    private sealed class FailingTranslator(InvalidOperationException failure) : ITranslator
    {
        public Task<IReadOnlyList<string>> TranslateAsync(IReadOnlyList<string> values, string language,
            CancellationToken cancellationToken) =>
            Task.FromException<IReadOnlyList<string>>(failure);
    }

    private sealed class RecordingTranslator : ITranslator
    {
        public List<string> Values { get; } = [];
        public string? Language { get; private set; }

        public Task<IReadOnlyList<string>> TranslateAsync(IReadOnlyList<string> values, string language,
            CancellationToken cancellationToken)
        {
            Values.AddRange(values);
            Language = language;
            return Task.FromResult<IReadOnlyList<string>>(Assert.Single(values) switch
            {
                "Science Fiction" => ["Mokslinė fantastika"],
                "A short plot." => ["Trumpas siužetas."],
                var value => throw new ArgumentException($"Unexpected translation input '{value}'.")
            });
        }
    }
    private static TemplateStore Store(params TemplateInfo[] templates) => new(templates);

    private static TemplateInfo Template(string id, string kind, string category, string language = "en",
        string mime = "video/*", string extensions = ".mkv", string body = "{{ Title }}") =>
        new(id, kind, category, language, TemplateInfo.DefaultSite, "1", mime, extensions, body);

    private static GenDescEntryContext MovieContext(params (string Key, string Value)[] extra)
    {
        var properties = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
        {
            ["Name"] = "Example.Movie.2024.1080p.mkv",
            ["Title"] = "Example Movie",
            ["mimetype"] = "video/x-matroska",
            ["ContentType"] = "video/x-matroska"
        };
        foreach (var pair in extra)
        {
            properties[pair.Key] = pair.Value;
        }

        var record = new CatalogRecord("entry", "Example.Movie.2024.1080p.mkv", CatalogRecordKind.File)
        {
            Properties = properties
        };
        return GenDescEntryContext.FromRecord(record);
    }

    [Fact]
    public void RenderFillsTheTemplateAndReportsTheCategory()
    {
        var store = Store(Template("movie", TemplateInfo.DescriptionKind, "movie"));

        var result = new GenDescRenderer(store).Render(MovieContext(), TemplateInfo.DescriptionKind, "en");

        Assert.Equal("Example Movie", result.Text);
        Assert.Equal("movie", result.Category);
        Assert.Equal("Movie", result.CategoryTitle);
        Assert.Equal("movie", result.Template.Id);
    }

    [Fact]
    public void NfoOverridesNamedBlocksAndPreservesTheSiteLayout()
    {
        const string layout = "╔ SITE ╗  \n\n\n{{ block details }}\n  Base {{ Title }}\n{{ endblock }}\n{{ block footer }}\n╚══════╝\n{{ endblock }}";
        const string body = "{{ extends }}\n{{ block details }}\n{{ parent() }}  Child\n{{ endblock }}";
        var baseTemplate = Template("site-layout", TemplateInfo.NfoLayoutKind, "other", body: layout);
        var child = Template("nfo", TemplateInfo.NfoKind, "movie", body: body);
        var standalone = Template("standalone", TemplateInfo.NfoKind, "movie", body: "Standalone");
        var store = Store(baseTemplate, child, standalone);

        Assert.Equal("╔ SITE ╗  \n\n\n  Base Example Movie\n  Child\n╚══════╝\n",
            new GenDescRenderer(store).Render(MovieContext(), TemplateInfo.NfoKind, "en", child.Id).Text);
        Assert.Equal("Standalone",
            new GenDescRenderer(store).Render(MovieContext(), TemplateInfo.NfoKind, "en", standalone.Id).Text);
    }

    [Theory]
    [InlineData("{{ extends }}\n{{ block missing }}\nValue\n{{ endblock }}", "not declared")]
    [InlineData("{{ extends }}\n{{ block body }}\nValue", "missing endblock")]
    public void InvalidOverridesReportTheBlockProblem(string body, string message)
    {
        var exception = Assert.Throws<TemplateSyntaxException>(() =>
            NfoTemplateInheritance.Compose(body, NfoTemplateInheritance.StarterLayout, "default"));
        Assert.Contains(message, exception.Message);
    }

    [Fact]
    public void NfoPreviewPreservesDosArtAndEnforces80Columns()
    {
        var preview = NfoPreview.Format("╔═╗\t🙂" + new string('x', 90));
        Assert.True(preview.WasLimited);
        Assert.Equal(80, preview.Text.Length);
        Assert.StartsWith("╔═╗     ?", preview.Text);
    }

    [Fact]
    public void VersionComesFromFileMetadataRatherThanTheTemplateRevision()
    {
        var store = Store(Template("version", TemplateInfo.DescriptionKind, "movie", body: "{{ Version }}"));
        var result = new GenDescRenderer(store).Render(MovieContext(("Version", "5.4.3")), TemplateInfo.DescriptionKind, "en");
        Assert.Equal("5.4.3", result.Text);
        Assert.Equal("1", result.Template.Version);
    }

    [Fact]
    public void StoredPropertiesAreTheOnlyTemplateVariables()
    {
        var store = Store(Template("stored", TemplateInfo.DescriptionKind, "movie",
            body: "{{ Name }}|{{ mimetype }}|{{ Category }}|{{ CategoryTitle }}"));
        var context = MovieContext(("Name", "Wrong"), ("Title", "Wrong"));

        var result = new GenDescRenderer(store).Render(context, TemplateInfo.DescriptionKind, "en");

        Assert.Equal("Wrong|video/x-matroska|movie|Movie", result.Text);
    }

    [Fact]
    public void HostAliasesAreNotSynthesized()
    {
        var store = Store(Template("aliases", TemplateInfo.DescriptionKind, "movie",
            body: "[{{ FileName }}][{{ Extension }}][{{ SizeBytes }}][{{ Path }}][{{ Directory }}]"));
        var context = MovieContext();

        var result = new GenDescRenderer(store).Render(context, TemplateInfo.DescriptionKind, "en");

        Assert.Equal("[][][][][]", result.Text);
    }

    [Fact]
    public void MetadataFactsChooseTheTemplateCategory()
    {
        var store = Store(Template("tv", TemplateInfo.DescriptionKind, "tv"));

        var result = new GenDescRenderer(store).Render(MovieContext(("Season", "1"), ("Episode", "2")),
            TemplateInfo.DescriptionKind, "en");

        Assert.Equal("tv", result.Category);
        Assert.Equal("TV Show", result.CategoryTitle);
    }

    [Fact]
    public void RequestedLanguageIsPreferred()
    {
        var store = Store(
            Template("english", TemplateInfo.DescriptionKind, "movie"),
            Template("lithuanian", TemplateInfo.DescriptionKind, "movie", "lt"));

        Assert.Equal("lithuanian",
            new GenDescRenderer(store).Render(MovieContext(), TemplateInfo.DescriptionKind, "lt").Template.Id);
        Assert.Equal("english",
            new GenDescRenderer(store).Render(MovieContext(), TemplateInfo.DescriptionKind, "en").Template.Id);
    }

    [Fact]
    public void MissingTemplateKindThrows()
    {
        var store = Store(Template("description", TemplateInfo.DescriptionKind, "movie"));

        var exception = Assert.Throws<GenDescGenerationException>(() =>
            new GenDescRenderer(store).Render(MovieContext(), TemplateInfo.NfoKind, "en"));

        Assert.Contains("no nfo template", exception.Message);
    }

    [Fact]
    public void EmptyRenderingThrows()
    {
        var store = Store(Template("empty", TemplateInfo.DescriptionKind, "movie", body: "{{ Missing }}   "));

        var exception = Assert.Throws<GenDescGenerationException>(() =>
            new GenDescRenderer(store).Render(MovieContext(), TemplateInfo.DescriptionKind, "en"));

        Assert.Contains("rendered no text", exception.Message);
    }

    [Fact]
    public void FromFileDescribesTheLocalFile()
    {
        using var workspace = new TestWorkspace();
        var path = workspace.CreateFile("Shows/Example.Movie.mkv", new byte[2048]);

        var context = GenDescEntryContext.FromFile(path);

        Assert.Equal("Example.Movie.mkv", context.FileName);
        Assert.Equal(".mkv", context.Extension);
        Assert.Equal("video/x-matroska", context.MimeType);
        Assert.Equal("Example.Movie.mkv", context.Properties["Name"]);
        Assert.Equal("2048", context.Properties["Size"]);
        Assert.Equal(Path.GetFullPath(path), context.Properties[KnownPropertyKeys.FullName]);
    }

    [Fact]
    public void FromFileRejectsAMissingFile()
    {
        using var workspace = new TestWorkspace();

        Assert.Throws<FileNotFoundException>(() =>
            GenDescEntryContext.FromFile(workspace.GetPath("absent.mkv")));
    }
}
