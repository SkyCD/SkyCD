using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Plugin.Feature.GenDesc.Configuration;
using SkyCD.Plugin.Feature.GenDesc.Localization;
using SkyCD.Plugin.Feature.GenDesc.Models;
using SkyCD.Plugin.Feature.GenDesc.Parsing;
using SkyCD.Plugin.Feature.GenDesc.ViewModels;
using SkyCD.SDK.Capabilities.Configuration;
using SkyCD.SDK.Capabilities.Media;
using SkyCD.TestSupport;
using SkyCD.UI.Localization;
using Xunit;

namespace SkyCD.Plugin.Feature.GenDesc.Tests;

public class GenDescTemplatesViewModelTests
{
    static GenDescTemplatesViewModelTests() => GenDescTestLocalization.EnsureRegistered();

    private static GenDescTemplatesViewModel Create(string directory,
        string templateKind = TemplateInfo.DescriptionKind) =>
        new(templateKind, directory);

    [Fact]
    public void CategoryMimeEditsApplyToEveryLanguageInThatSiteAndCategory()
    {
        using var workspace = new TestWorkspace();
        var viewModel = new GenDescTemplatesViewModel(TemplateInfo.DescriptionKind, workspace.Root, new TestMimeRegistry());
        var site = Assert.Single(viewModel.TemplateTree);
        viewModel.SelectedTreeNode = Assert.Single(site.Children, node => node.Category == "movie");
        Assert.True(viewModel.IsEditingCategory);

        viewModel.CategoryMimeSearch = "matroska";
        var matroska = Assert.Single(viewModel.VisibleCategoryMimeChoices);
        Assert.True(matroska.IsSelected);
        matroska.IsSelected = false;
        Assert.True(viewModel.SaveDrafts());

        var templates = TemplateStore.Load(workspace.Root).ForKind(TemplateInfo.DescriptionKind);
        Assert.All(templates.Where(template => template.Category == "movie"),
            template => Assert.DoesNotContain("video/x-matroska", template.MimeList));
        Assert.All(templates.Where(template => template.Category == "tv"),
            template => Assert.Contains("video/x-matroska", template.MimeList));
    }

    [Fact]
    public void LegacyExtensionFilterIsPreservedUntilTheMimeSelectionChanges()
    {
        using var workspace = new TestWorkspace();
        File.WriteAllText(Path.Combine(workspace.Root, "legacy-mime.tpl"),
            "## id=legacy-mime\n## kind=description\n## ext=.mkv .unknown\n{{ Title }}");
        var viewModel = new GenDescTemplatesViewModel(TemplateInfo.DescriptionKind, workspace.Root, new TestMimeRegistry());
        viewModel.SelectedTemplate = viewModel.Templates.Single(template => template.Id == "legacy-mime");
        Assert.True(viewModel.HasLegacyExtensionFilter);
        Assert.True(viewModel.MimeChoices.Single(choice => choice.Label == "video/x-matroska").IsSelected);
        viewModel.EditorBody = "{{ Year }}";
        viewModel.SaveCommand.Execute(null);

        var preserved = TemplateStore.Load(workspace.Root).Find("legacy-mime")!;
        Assert.Equal(new[] { ".mkv", ".unknown" }, preserved.ExtensionList);
        Assert.Empty(preserved.MimeList);

        viewModel.MimeChoices.Single(choice => choice.Label == "video/mp4").IsSelected = true;
        viewModel.SaveCommand.Execute(null);

        var converted = TemplateStore.Load(workspace.Root).Find("legacy-mime")!;
        Assert.Empty(converted.ExtensionList);
        Assert.Equal(new[] { "video/mp4", "video/x-matroska" }, converted.MimeList);
    }

    [Theory]
    [InlineData(GenDescConfigurationPlugin.InfoFilesConfigurationId)]
    [InlineData(GenDescConfigurationPlugin.PostDescriptionsConfigurationId)]
    public async Task OptionsPagePreparesTemplateDraftOffCallingThread(string configurationId)
    {
        using var workspace = new TestWorkspace();
        var callingThread = 0;
        var preparationThread = 0;
        var capability = new GenDescConfigurationPlugin { TemplateDirectory = workspace.Root };
        capability.InitializeMimeTypeRegistry(new TestMimeRegistry(() =>
            preparationThread = Environment.CurrentManagedThreadId));

        // Use a dedicated caller so the thread pool cannot reuse its thread after the await.
        using var page = await Task.Factory.StartNew(() =>
        {
            callingThread = Environment.CurrentManagedThreadId;
            return capability.CreatePageAsync(new PluginConfigurationRequest { ConfigurationId = configurationId });
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default).Unwrap();

        Assert.NotEqual(0, preparationThread);
        Assert.NotEqual(callingThread, preparationThread);
    }

    private sealed class TestMimeRegistry(Action? onRead = null) : IMimeTypeRegistry
    {
        public IReadOnlyList<MimeTypeRegistration> GetMimeTypes()
        {
            onRead?.Invoke();
            return [new("video/mp4", [".mp4"]), new("video/x-matroska", [".mkv"])];
        }
    }

    [Fact]
    public void PageListsOnlyItsKindsTemplates()
    {
        using var workspace = new TestWorkspace();

        var descriptionPage = Create(workspace.Root);
        Assert.NotEmpty(descriptionPage.Templates);
        Assert.All(descriptionPage.Templates,
            template => Assert.Equal(TemplateInfo.DescriptionKind, template.Kind));
        Assert.NotNull(descriptionPage.SelectedTemplate);
        Assert.Equal(descriptionPage.SelectedTemplate!.Body, descriptionPage.EditorBody);

        var infoPage = Create(workspace.Root, TemplateInfo.NfoKind);
        Assert.NotEmpty(infoPage.Templates);
        Assert.All(infoPage.Templates, template => Assert.Equal(TemplateInfo.NfoKind, template.Kind));
        Assert.Contains(infoPage.Templates, template => template.Category == "movie");
    }

    [Fact]
    public void TreeGroupsVariantsBySiteCategoryAndLanguageAndCreatesTemplatesInThatBranch()
    {
        using var workspace = new TestWorkspace();
        File.WriteAllText(Path.Combine(workspace.Root, "movie-lt-variant.tpl"),
            "## id=movie-lt-variant\n## kind=description\n## category=movie\n## lang=lt\nVariant");
        File.WriteAllText(Path.Combine(workspace.Root, "example-movie-lt.tpl"),
            "## id=example-movie-lt\n## kind=description\n## category=movie\n## lang=lt\n## site=example\nExample");
        var viewModel = Create(workspace.Root);

        var defaults = Assert.Single(viewModel.TemplateTree, node => node.Site == TemplateInfo.DefaultSite);
        var movies = Assert.Single(defaults.Children, node => node.Category == "movie");
        var lithuanian = Assert.Single(movies.Children, node => node.Language == "lt");
        Assert.Equal("🇱🇹", lithuanian.LanguageFlag);
        var english = Assert.Single(movies.Children, node => node.Language == "en");
        Assert.Equal("🇬🇧", english.LanguageFlag);
        Assert.Equal(2, lithuanian.Children.Count);

        var variant = Assert.Single(lithuanian.Children, node => node.Template?.Id == "movie-lt-variant");
        viewModel.SelectedTreeNode = variant;
        Assert.Same(variant.Template, viewModel.SelectedTemplate);
        Assert.Equal("Variant", viewModel.EditorBody);

        var example = Assert.Single(viewModel.TemplateTree, node => node.Site == "example");
        viewModel.SelectedTreeNode = Assert.Single(Assert.Single(example.Children).Children);
        Assert.Equal("Example", viewModel.EditorBody);
        viewModel.NewCommand.Execute(null);
        viewModel.SaveCommand.Execute(null);

        var saved = TemplateStore.Load(workspace.Root).Find("custom-template");
        Assert.NotNull(saved);
        Assert.Equal("movie", saved.Category);
        Assert.Equal("lt", saved.Language);
        Assert.Equal("example", saved.Site);
        Assert.Equal(saved, viewModel.SelectedTreeNode?.Template);
    }

    [Fact]
    public void NewTemplateCanBeReopenedInItsLanguageBranchBeforeSaving()
    {
        using var workspace = new TestWorkspace();
        var viewModel = Create(workspace.Root);
        GenDescTemplateTreeNode MovieLanguage(string language) => viewModel.TemplateTree
            .Single(site => site.Site == TemplateInfo.DefaultSite).Children
            .Single(category => category.Category == "movie").Children
            .Single(node => node.Language == language);

        viewModel.SelectedTreeNode = MovieLanguage("en");
        viewModel.NewCommand.Execute(null);

        var draft = Assert.Single(MovieLanguage("en").Children, node => node.Title == "custom-template");
        Assert.Same(draft, viewModel.SelectedTreeNode);
        viewModel.EditorBody = "{{ Year }}";
        viewModel.SelectedTreeNode = MovieLanguage("lt");
        Assert.Equal("lt", viewModel.EditorLanguage);
        viewModel.SelectedTreeNode = draft;

        Assert.Equal("{{ Year }}", viewModel.EditorBody);
        Assert.Null(TemplateStore.Load(workspace.Root).Find("custom-template"));
        Assert.True(viewModel.SaveDrafts());
        Assert.Equal("{{ Year }}", TemplateStore.Load(workspace.Root).Find("custom-template")!.Body);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void DeletingOrReloadingRemovesAnUnsavedTemplate(bool delete)
    {
        using var workspace = new TestWorkspace();
        var viewModel = Create(workspace.Root);
        viewModel.NewCommand.Execute(null);
        Assert.Equal("custom-template", viewModel.SelectedTreeNode?.Template?.Id);

        if (delete)
        {
            viewModel.DeleteCommand.Execute(null);
        }
        else
        {
            viewModel.ReloadCommand.Execute(null);
        }

        Assert.DoesNotContain(viewModel.Templates, template => template.Id == "custom-template");
        Assert.True(viewModel.SaveDrafts());
        Assert.Null(TemplateStore.Load(workspace.Root).Find("custom-template"));
    }

    [Fact]
    public void NewTemplatesAreCreatedWithThePageKind()
    {
        using var workspace = new TestWorkspace();
        var viewModel = Create(workspace.Root, TemplateInfo.NfoKind);
        viewModel.NewCommand.Execute(null);
        viewModel.EditorBody = "{{ Title }}";

        viewModel.SaveCommand.Execute(null);

        Assert.Equal(string.Empty, viewModel.ErrorText);
        Assert.Equal(TemplateInfo.NfoKind, TemplateStore.Load(workspace.Root).Find("custom-template")!.Kind);
        Assert.All(viewModel.Templates, template => Assert.Equal(TemplateInfo.NfoKind, template.Kind));
    }

    [Fact]
    public void SaveWritesTheEditedTemplate()
    {
        using var workspace = new TestWorkspace();
        var viewModel = Create(workspace.Root);
        viewModel.NewCommand.Execute(null);
        viewModel.EditorBody = "{{ Title }}";

        viewModel.SaveCommand.Execute(null);

        Assert.Equal(LocalizationService.Current.Get(GenDescKeys.Saved), viewModel.StatusText);
        Assert.Equal(string.Empty, viewModel.ErrorText);
        var path = Path.Combine(workspace.Root, "custom-template.tpl");
        Assert.True(File.Exists(path));
        Assert.Equal("custom-template", viewModel.SelectedTemplate!.Id);
        Assert.Equal("{{ Title }}", TemplateStore.Load(workspace.Root).Find("custom-template")!.Body);
    }

    [Fact]
    public void SelectingAnNfoSiteEditsItsBaseAndChildPreviewUsesTheUnsavedLayout()
    {
        using var workspace = new TestWorkspace();
        var viewModel = Create(workspace.Root, TemplateInfo.NfoKind);
        var child = viewModel.SelectedTemplate!;
        viewModel.SelectedTreeNode = Assert.Single(viewModel.TemplateTree);
        Assert.True(viewModel.IsEditingSiteLayout);
        viewModel.EditorBody = "Site\n{{ block body }}\nDefault\n{{ endblock }}";
        viewModel.SelectedTemplate = child;
        viewModel.EditorBody = "{{ extends }}\n{{ block body }}\n{{ parent() }}Example\n{{ endblock }}";

        Assert.Equal("Site\nDefault\nExample\n", viewModel.PreviewText);
        Assert.True(viewModel.SaveDrafts());
        var saved = TemplateStore.Load(workspace.Root);
        Assert.NotNull(saved.FindNfoLayout(child.Site));
        Assert.StartsWith("{{ extends }}", saved.Find(child.Id)!.Body);
    }

    [Fact]
    public void SavingValidatesAndPersistsEditsAcrossTemplateSelections()
    {
        using var workspace = new TestWorkspace();
        var viewModel = Create(workspace.Root);
        var first = viewModel.SelectedTemplate!;
        var second = viewModel.Templates.First(template => template.Id != first.Id);

        viewModel.EditorBody = "{{ if Year }}unclosed";
        viewModel.SelectedTemplate = second;
        viewModel.EditorBody = "{{ Year }}";

        Assert.False(viewModel.SaveDrafts());
        Assert.Equal(first.Id, viewModel.SelectedTemplate?.Id);
        Assert.Equal(second.Body, TemplateStore.Load(workspace.Root).Find(second.Id)!.Body);

        viewModel.EditorBody = "{{ Title }}";
        Assert.True(viewModel.SaveDrafts());

        var saved = TemplateStore.Load(workspace.Root);
        Assert.Equal("{{ Title }}", saved.Find(first.Id)!.Body);
        Assert.Equal("{{ Year }}", saved.Find(second.Id)!.Body);
    }

    [Fact]
    public void InvalidIdentifiersAreRejected()
    {
        using var workspace = new TestWorkspace();
        var viewModel = Create(workspace.Root);
        viewModel.NewCommand.Execute(null);
        viewModel.EditorId = "Not Valid!";

        viewModel.SaveCommand.Execute(null);

        Assert.Equal(LocalizationService.Current.Get(GenDescKeys.InvalidId), viewModel.ErrorText);
        Assert.DoesNotContain(viewModel.Templates, template => template.Id == "not valid!");
    }

    [Fact]
    public void InvalidMimeTypesAreRejected()
    {
        using var workspace = new TestWorkspace();
        var viewModel = Create(workspace.Root);
        viewModel.NewCommand.Execute(null);
        viewModel.EditorMime = "not-a-mime";

        viewModel.SaveCommand.Execute(null);

        Assert.Contains(LocalizationService.Current.Get(GenDescKeys.InvalidMime), viewModel.ErrorText);
    }

    [Fact]
    public void InvalidExtensionsAreRejected()
    {
        using var workspace = new TestWorkspace();
        var viewModel = Create(workspace.Root);
        viewModel.NewCommand.Execute(null);
        viewModel.EditorExtensions = "a/b";

        viewModel.SaveCommand.Execute(null);

        Assert.Contains(LocalizationService.Current.Get(GenDescKeys.InvalidExtension), viewModel.ErrorText);
    }

    [Fact]
    public void BrokenBodiesAreRejected()
    {
        using var workspace = new TestWorkspace();
        var viewModel = Create(workspace.Root);
        viewModel.NewCommand.Execute(null);
        viewModel.EditorBody = "{{ if Year }}unclosed";

        viewModel.SaveCommand.Execute(null);

        Assert.Contains("was not found", viewModel.ErrorText);
    }

    [Fact]
    public void PreviewRendersWithSampleFacts()
    {
        using var workspace = new TestWorkspace();
        var viewModel = Create(workspace.Root);

        viewModel.SelectedTemplate = viewModel.Templates.Single(template => template.Id == "default-description-movie");
        viewModel.EditorBody = "{{ Name }}";

        Assert.Equal("Example.Movie.2024.1080p.BluRay.x264-GROUP", viewModel.PreviewText);
        Assert.Equal(string.Empty, viewModel.PreviewError);
    }

    [Fact]
    public void AudiobookNfoPreviewExercisesTheCreditsAndAudioBranches()
    {
        using var workspace = new TestWorkspace();
        var viewModel = Create(workspace.Root, TemplateInfo.NfoKind);
        var site = viewModel.TemplateTree.Single(node => node.Site == TemplateInfo.DefaultSite);
        var category = site.Children.Single(node => node.Category == "audiobook");

        viewModel.SelectedTreeNode = category.Children.Single(node => node.Template?.Language == "en");

        Assert.Contains("Example Audiobook", viewModel.PreviewText);
        Assert.Contains("Author: Iris Vale", viewModel.PreviewText);
        Assert.Contains("Narrator: Rowan Reed", viewModel.PreviewText);
        Assert.Contains("Publisher: Northwind Audio", viewModel.PreviewText);
        Assert.Contains("Bitrate: 96 kbps", viewModel.PreviewText);
        Assert.Contains("Format: AAC", viewModel.PreviewText);
        Assert.DoesNotContain("Example Movie", viewModel.PreviewText);
        Assert.Empty(viewModel.PreviewError);
    }

    [Theory]
    [InlineData("audiobook", "Example.Audiobook.m4b", "audio/mp4", "Rowan Reed")]
    [InlineData("comic", "Example.Comic.cbz", "application/vnd.comicbook+zip", "Example Comics")]
    [InlineData("course", "Example.Course.mp4", "video/mp4", "Morgan Lane")]
    [InlineData("ebook", "Example.Ebook.epub", "application/epub+zip", "Iris Vale")]
    [InlineData("font", "Example.Font.otf", "font/otf", "Example Foundry")]
    [InlineData("game", "Example.Game.iso", "application/x-iso9660-image", "Example Games")]
    [InlineData("image", "Example.Image.png", "image/png", "3840 x 2160")]
    [InlineData("movie", "Example.Movie.2024.1080p.BluRay.x264-GROUP.mkv", "video/x-matroska", "Jane Director")]
    [InlineData("music", "Example.Track.flac", "audio/flac", "Example Artist")]
    [InlineData("other", "Example.File.dat", "application/octet-stream", "Data file")]
    [InlineData("rom", "Example.ROM.nes", "application/octet-stream", "Example Cartridge Co.")]
    [InlineData("software", "Example.Software.msi", "application/x-msdownload", "Windows 11")]
    [InlineData("tv", "Example.Show.S01E02.mkv", "video/x-matroska", "A New Start")]
    public void NfoPreviewUsesFactsForTheSelectedCategory(
        string category, string fileName, string mimeType, string sampleField)
    {
        using var workspace = new TestWorkspace();
        var viewModel = Create(workspace.Root, TemplateInfo.NfoKind);

        viewModel.SelectedTemplate = viewModel.Templates.Single(template =>
            template.Id == $"default-nfo-{category}");

        Assert.Contains(fileName, viewModel.PreviewText);
        Assert.Contains(mimeType, viewModel.PreviewText);
        Assert.Contains(sampleField, viewModel.PreviewText);
        Assert.Empty(viewModel.PreviewError);
    }

    [Fact]
    public void PreviewReportsSyntaxErrors()
    {
        using var workspace = new TestWorkspace();
        var viewModel = Create(workspace.Root);

        viewModel.EditorBody = "{{ Name | nope }}";

        Assert.Equal(string.Empty, viewModel.PreviewText);
        Assert.Contains("was not found", viewModel.PreviewError);
    }

    [Fact]
    public void DeleteRemovesASavedTemplate()
    {
        using var workspace = new TestWorkspace();
        var viewModel = Create(workspace.Root);
        viewModel.NewCommand.Execute(null);
        viewModel.EditorBody = "{{ Title }}";
        viewModel.SaveCommand.Execute(null);
        var saved = viewModel.SelectedTemplate!;

        viewModel.DeleteCommand.Execute(null);

        Assert.Equal(LocalizationService.Current.Get(GenDescKeys.Deleted), viewModel.StatusText);
        Assert.DoesNotContain(viewModel.Templates, template => template.Id == saved.Id);
        Assert.False(File.Exists(Path.Combine(workspace.Root, saved.Id + ".tpl")));
    }

    [Fact]
    public void DuplicateWithoutSelectionReportsIt()
    {
        using var workspace = new TestWorkspace();
        var viewModel = Create(workspace.Root);
        viewModel.SelectedTreeNode = viewModel.TemplateTree[0].Children[0];

        viewModel.DuplicateCommand.Execute(null);

        Assert.Equal(LocalizationService.Current.Get(GenDescKeys.MissingSelection), viewModel.ErrorText);
    }

    [Fact]
    public async Task ExportWritesTheSelectedTemplate()
    {
        using var workspace = new TestWorkspace();
        var picker = new RecordingFilePicker { SaveResult = workspace.GetPath("exported.tpl") };
        var viewModel = Create(workspace.Root);

        await viewModel.ExportAsync(picker);

        var request = Assert.Single(picker.SaveRequests);
        Assert.Equal(".tpl", request.FileType.Pattern.TrimStart('*'));
        Assert.Equal(viewModel.SelectedTemplate!.Id + ".tpl", request.SuggestedFileName);
        Assert.True(File.Exists(workspace.GetPath("exported.tpl")));
        Assert.Contains("## id=", await File.ReadAllTextAsync(workspace.GetPath("exported.tpl")));
        Assert.Equal(LocalizationService.Current.Format(GenDescKeys.Exported, workspace.GetPath("exported.tpl")),
            viewModel.StatusText);
    }

    [Fact]
    public async Task ImportLoadsATemplateIntoTheEditor()
    {
        using var workspace = new TestWorkspace();
        var path = workspace.GetPath("incoming.tpl");
        await File.WriteAllTextAsync(path,
            "## id=imported\n## kind=description\n## category=tv\n## lang=en\n{{ Name }}");
        var viewModel = Create(workspace.Root);
        var picker = new RecordingFilePicker { OpenResult = path };

        await viewModel.ImportAsync(picker);

        Assert.Single(picker.OpenRequests);
        Assert.Equal("imported", viewModel.EditorId);
        Assert.Equal("tv", viewModel.EditorCategory);
        Assert.Equal("{{ Name }}", viewModel.EditorBody);
        Assert.Equal(LocalizationService.Current.Format(GenDescKeys.Imported, path), viewModel.StatusText);
    }

    [Fact]
    public async Task ImportWithoutAKindUsesThePageKind()
    {
        using var workspace = new TestWorkspace();
        var sourceDirectory = workspace.GetPath("incoming");
        Directory.CreateDirectory(sourceDirectory);
        var path = Path.Combine(sourceDirectory, "incoming.tpl");
        await File.WriteAllTextAsync(path, "## id=imported-nfo\n## category=movie\n{{ Name }}");
        var viewModel = Create(workspace.Root, TemplateInfo.NfoKind);
        var picker = new RecordingFilePicker { OpenResult = path };

        await viewModel.ImportAsync(picker);
        viewModel.SaveCommand.Execute(null);

        Assert.Equal(string.Empty, viewModel.ErrorText);
        Assert.Equal(TemplateInfo.NfoKind, TemplateStore.Load(workspace.Root).Find("imported-nfo")!.Kind);
    }

    [Fact]
    public async Task ImportWithoutAPickerReportsIt()
    {
        using var workspace = new TestWorkspace();
        var viewModel = Create(workspace.Root);

        await viewModel.ImportAsync(null);

        Assert.Equal(LocalizationService.Current.Get(GenDescKeys.NoPicker), viewModel.ErrorText);
    }

    [Fact]
    public void ReloadRereadsTheDirectory()
    {
        using var workspace = new TestWorkspace();
        var viewModel = Create(workspace.Root);
        var id = viewModel.SelectedTemplate!.Id;
        File.WriteAllText(Path.Combine(workspace.Root, id + ".tpl"), "hand edited");

        viewModel.ReloadCommand.Execute(null);

        var reloaded = viewModel.Templates.Single(template => template.Id == id);
        Assert.Equal("hand edited", reloaded.Body);
    }
}
