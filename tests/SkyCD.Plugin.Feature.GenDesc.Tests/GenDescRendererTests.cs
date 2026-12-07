using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using System.Threading;
using SkyCD.Plugin.Feature.Translation.Provisioning;
using SkyCD.Plugin.Feature.GenDesc.Exceptions;
using SkyCD.Plugin.Feature.GenDesc.Models;
using SkyCD.Plugin.Feature.GenDesc.Parsing;
using SkyCD.Plugin.Feature.GenDesc.Rendering;
using SkyCD.SDK.Capabilities.Media;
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
        Assert.Equal("A short plot.", context.Facts["Plot"]);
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
        string mime = "video/*", string extensions = ".mkv", string body = "{{ default(\"Title\", Name) }}") =>
        new(id, kind, category, language, TemplateInfo.DefaultSite, "1", mime, extensions, body);

    private static DescriptionEntryFacts MovieContext(params (string Key, string Value)[] extra)
    {
        var facts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Name"] = "Example.Movie.2024.1080p",
            ["Title"] = "Example Movie",
            ["FileName"] = "Example.Movie.2024.1080p.mkv",
            ["MimeType"] = "video/x-matroska"
        };
        foreach (var pair in extra)
        {
            facts[pair.Key] = pair.Value;
        }

        return new DescriptionEntryFacts("Example.Movie.2024.1080p.mkv", ".mkv", "video/x-matroska", facts);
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
    public void LocalIdentityFactsWinOverHostValues()
    {
        var store = Store(Template("identity", TemplateInfo.DescriptionKind, "movie",
            body: "{{ Name }}|{{ FileName }}|{{ Extension }}|{{ MimeType }}|{{ Category }}|{{ CategoryTitle }}"));
        var context = MovieContext(("Name", "Wrong"), ("FileName", "Wrong.mkv"), ("Title", "Wrong"));

        var result = new GenDescRenderer(store).Render(context, TemplateInfo.DescriptionKind, "en");

        Assert.Equal("Example.Movie.2024.1080p|Example.Movie.2024.1080p.mkv|.mkv|video/x-matroska|movie|Movie",
            result.Text);
    }

    [Fact]
    public void MissingTitleFallsBackToTheFileNameWithoutExtension()
    {
        var store = Store(Template("title", TemplateInfo.DescriptionKind, "movie", body: "{{ Title }}"));
        var context = new DescriptionEntryFacts("Some.File.mkv", ".mkv", "video/x-matroska",
            new Dictionary<string, string>());

        var result = new GenDescRenderer(store).Render(context, TemplateInfo.DescriptionKind, "en");

        Assert.Equal("Some.File", result.Text);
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
    public async Task FromFileAsyncDescribesTheLocalFile()
    {
        using var workspace = new TestWorkspace();
        var path = workspace.CreateFile("Shows/Example.Movie.mkv", new byte[2048]);

        var context = await GenDescRenderer.FromFileAsync(path);

        Assert.Equal("Example.Movie.mkv", context.FileName);
        Assert.Equal(".mkv", context.Extension);
        Assert.Equal("video/x-matroska", context.MimeType);
        Assert.Equal("Example.Movie", context.Facts["Name"]);
        Assert.Equal("2048", context.Facts["SizeBytes"]);
        Assert.Equal("2 KB", context.Facts["Size"]);
        Assert.Equal(Path.GetFullPath(path), context.Facts["Path"]);
        Assert.Equal(Path.GetDirectoryName(Path.GetFullPath(path)), context.Facts["Directory"]);
    }

    [Fact]
    public async Task FromFileAsyncRejectsAMissingFile()
    {
        using var workspace = new TestWorkspace();

        await Assert.ThrowsAsync<FileNotFoundException>(() =>
            GenDescRenderer.FromFileAsync(workspace.GetPath("absent.mkv")));
    }
}
