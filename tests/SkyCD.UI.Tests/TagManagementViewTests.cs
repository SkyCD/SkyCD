using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DryIoc;
using SkyCD.App.Views;
using SkyCD.Database.CouchbaseLite;
using SkyCD.Core.DependencyInjection;
using SkyCD.Documents;
using SkyCD.Documents.Collections;
using SkyCD.Documents.Enum;
using SkyCD.Documents.Repository;
using SkyCD.Presentation.Tags;
using SkyCD.Presentation.UndoRedo;
using SkyCD.Presentation.ViewModels;
using SkyCD.UI.Dialogs;
using SkyCD.TestSupport;
using SkyCD.UI.Controls.Lists;
using SkyCD.Presentation.Localization;
using SkyCD.UI.Localization;
using Xunit;

namespace SkyCD.UI.Tests;

public sealed class TagManagementViewTests : IDisposable
{
    private readonly AppDataSandbox sandbox = new();
    private readonly List<MainWindowViewModel> viewModels = [];
    private DryIoc.Container? container;
    private bool disposed;

    public void Dispose()
    {
        if (disposed)
        {
            return;
        }

        disposed = true;

        // A view model stays subscribed to the process-wide localization service until it is disposed. The
        // container below closes the database, so an undiscarded view model would later answer a culture
        // change by querying the closed native handle.
        DisposeViewModels();
        container?.Dispose();

        // The sandbox deletes its directory, so the container above is released first.
        sandbox.Dispose();
    }

    private void DisposeViewModels()
    {
        foreach (var viewModel in viewModels)
        {
            viewModel.Dispose();
        }

        viewModels.Clear();
    }

    private sealed record Fixture(
        RepositoryManager Repositories,
        CatalogDocumentRepository Catalog,
        TagDocumentRepository Tags,
        CatalogTagService Service,
        MainWindowViewModel ViewModel,
        string SciFiTagId,
        string DramaTagId);

    private Fixture CreateFixture()
    {
        DisposeViewModels();
        var created = new DryIoc.Container();
        container?.Dispose();
        container = created;
        new CouchbaseServiceRegistrator().RegisterServices(created);
        var repositories = created.Resolve<RepositoryManager>();
        var catalog = (CatalogDocumentRepository)repositories.For<CatalogDocument>();
        var tags = (TagDocumentRepository)repositories.For<TagDocument>();

        Save(catalog, new CatalogDocument { Id = "library", Name = "Library", Type = CatalogDocumentType.Folder, Properties = new PropertiesCollection() });
        Save(catalog, new CatalogDocument { Id = "movies", Name = "Movies", ParentId = "library", Type = CatalogDocumentType.Folder, Properties = new PropertiesCollection() });
        Save(catalog, new CatalogDocument { Id = "scifi", Name = "Sci-Fi", ParentId = "movies", Type = CatalogDocumentType.Folder, Properties = new PropertiesCollection() });
        Save(catalog, new CatalogDocument { Id = "interstellar", Name = "Interstellar.mkv", ParentId = "scifi", Type = CatalogDocumentType.File, Size = 4096, Properties = new PropertiesCollection() });
        Save(catalog, new CatalogDocument { Id = "odyssey", Name = "Odyssey.mp4", ParentId = "scifi", Type = CatalogDocumentType.File, Size = 2048, Properties = new PropertiesCollection() });
        Save(catalog, new CatalogDocument { Id = "drama", Name = "Drama", ParentId = "movies", Type = CatalogDocumentType.Folder, Properties = new PropertiesCollection() });

        var service = new CatalogTagService(catalog, tags);
        var sciFi = service.CreateTag("SciFi");
        var drama = service.CreateTag("Drama");
        service.AssignTags(["interstellar"], [sciFi.Id]);
        service.AssignTags(["drama"], [drama.Id]);

        var viewModel = new MainWindowViewModel(repositories);
        viewModels.Add(viewModel);
        return new Fixture(repositories, catalog, tags, service, viewModel, sciFi.Id, drama.Id);
    }

    private static void Save(CatalogDocumentRepository catalog, CatalogDocument document)
    {
        catalog.Save(document.Id, document);
    }

    [AvaloniaFact]
    public void FixtureTeardown_UnsubscribesTheViewModelBeforeTheDatabaseCloses()
    {
        var previousCulture = LocalizationService.Current.CurrentCulture;
        var fixture = CreateFixture();
        try
        {
            Dispose();

            // Localization is process-wide, so it reaches every live view model; a view model that outlived
            // its closed database would fail this call inside the native query.
            LocalizationService.Current.SetCulture(CultureInfo.GetCultureInfo("lt"));
            GC.KeepAlive(fixture);
        }
        finally
        {
            LocalizationService.Current.SetCulture(previousCulture);
        }
    }

    private static BrowserTreeNode FindNode(MainWindowViewModel viewModel, string key) =>
        Flatten(viewModel.TreeNodes).First(node => node.Key == key);

    private static IEnumerable<BrowserTreeNode> Flatten(IEnumerable<BrowserTreeNode> nodes)
    {
        foreach (var node in nodes)
        {
            yield return node;
            foreach (var child in Flatten(node.Children))
            {
                yield return child;
            }
        }
    }

    private static void SelectInFolder(MainWindowViewModel viewModel, string nodeKey, params string[] names)
    {
        viewModel.SelectedTreeNode = FindNode(viewModel, nodeKey);
        Dispatcher.UIThread.RunJobs();
        var selected = viewModel.BrowserItems
            .Where(item => names.Contains(item.Name, StringComparer.OrdinalIgnoreCase))
            .ToList();
        viewModel.SelectedBrowserItems = new List<CatalogDocument>(selected);
        Dispatcher.UIThread.RunJobs();
    }

    private static MainMenuItemViewModel TagsParent(MainWindowViewModel viewModel) =>
        viewModel.BrowserContextMenuItems.Single(item => item.Key == "edit_tags");

    private static MainMenuItemViewModel TagItem(MainWindowViewModel viewModel, string tagId) =>
        TagsParent(viewModel).Items
            .OfType<MainMenuItemViewModel>()
            .Single(item => string.Equals(item.CommandParameter as string, tagId, StringComparison.Ordinal));

    [AvaloniaFact]
    public void MixedSelection_ShowsTristateTagIcons()
    {
        var fixture = CreateFixture();

        SelectInFolder(fixture.ViewModel, "scifi", "Interstellar.mkv", "Odyssey.mp4");
        Assert.Equal("◐", TagItem(fixture.ViewModel, fixture.SciFiTagId).Icon);
        Assert.Equal("☐", TagItem(fixture.ViewModel, fixture.DramaTagId).Icon);

        SelectInFolder(fixture.ViewModel, "scifi", "Interstellar.mkv");
        Assert.Equal("☑", TagItem(fixture.ViewModel, fixture.SciFiTagId).Icon);
        Assert.Equal("☐", TagItem(fixture.ViewModel, fixture.DramaTagId).Icon);
    }

    [AvaloniaFact]
    public async Task ToggleTag_AddOnlyToMissingWithoutTouchingOthers_ThenUndoes()
    {
        var fixture = CreateFixture();

        SelectInFolder(fixture.ViewModel, "scifi", "Interstellar.mkv", "Odyssey.mp4");
        fixture.ViewModel.ToggleTagForEntriesCommand.Execute(fixture.SciFiTagId);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal([fixture.SciFiTagId], fixture.Service.GetEntryTagIds("interstellar"));
        Assert.Equal([fixture.SciFiTagId], fixture.Service.GetEntryTagIds("odyssey"));
        Assert.Equal("☑", TagItem(fixture.ViewModel, fixture.SciFiTagId).Icon);

        await fixture.ViewModel.UndoCommand.ExecuteAsync(null);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal([fixture.SciFiTagId], fixture.Service.GetEntryTagIds("interstellar"));
        Assert.Empty(fixture.Service.GetEntryTagIds("odyssey"));
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ToggleTag_PreservesTheBrowserSelectionAcrossMultipleMenuActions(bool quickFind)
    {
        var fixture = CreateFixture();
        var viewModel = fixture.ViewModel;
        viewModel.SelectedTreeNode = FindNode(viewModel, "scifi");
        if (quickFind)
        {
            var resultsReady = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            viewModel.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName == nameof(MainWindowViewModel.VisibleBrowserItems) &&
                    viewModel.VisibleBrowserItems.Count == 2)
                {
                    resultsReady.TrySetResult();
                }
            };
            viewModel.QuickFindQuery = ".m";
            await resultsReady.Task.WaitAsync(TimeSpan.FromSeconds(5));
        }

        var browser = new BrowserItemsView { ViewMode = BrowserViewMode.List, DataContext = viewModel };
        using var itemsBinding = browser.Bind(BrowserItemsView.ItemsSourceProperty,
            new Binding(nameof(MainWindowViewModel.VisibleBrowserItems)));
        using var itemBinding = browser.Bind(BrowserItemsView.SelectedItemProperty,
            new Binding(nameof(MainWindowViewModel.SelectedBrowserItem)));
        using var selectionBinding = browser.Bind(BrowserItemsView.SelectedItemsProperty,
            new Binding(nameof(MainWindowViewModel.SelectedBrowserItems)));
        var window = new Window { Content = browser };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        try
        {
            var list = browser.FindControl<ListBox>("ListModeListBox")!;
            var selected = viewModel.BrowserItems.ToArray();
            Assert.Equal(2, selected.Length);
            list.Selection.Select(0);
            list.Selection.Select(1);
            Dispatcher.UIThread.RunJobs();

            var expectedIds = selected.Select(entry => entry.Id).ToArray();
            Assert.Equal(expectedIds, list.SelectedItems!.OfType<CatalogDocument>().Select(entry => entry.Id));

            foreach (var (tagId, assigned) in new[]
                     {
                         (fixture.SciFiTagId, true),
                         (fixture.DramaTagId, true),
                         (fixture.SciFiTagId, false)
                     })
            {
                var menuItem = TagItem(viewModel, tagId);
                menuItem.Command!.Execute(menuItem.CommandParameter);
                Dispatcher.UIThread.RunJobs();

                Assert.Equal(expectedIds, list.SelectedItems!.OfType<CatalogDocument>().Select(entry => entry.Id));
                Assert.Equal(expectedIds, viewModel.SelectedBrowserItems.OfType<CatalogDocument>().Select(entry => entry.Id));
                Assert.All(expectedIds, id => Assert.Equal(assigned, fixture.Service.GetEntryTagIds(id).Contains(tagId)));
            }
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void ToggleTag_RemovesEverywhereWhenAllAssigned()
    {
        var fixture = CreateFixture();

        SelectInFolder(fixture.ViewModel, "scifi", "Interstellar.mkv");
        Assert.Equal("☑", TagItem(fixture.ViewModel, fixture.SciFiTagId).Icon);

        fixture.ViewModel.ToggleTagForEntriesCommand.Execute(fixture.SciFiTagId);
        Dispatcher.UIThread.RunJobs();

        Assert.Empty(fixture.Service.GetEntryTagIds("interstellar"));
        Assert.Equal("☐", TagItem(fixture.ViewModel, fixture.SciFiTagId).Icon);
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void ManagerDialog_ResultsAndOpenStayBesideTheTagActions(bool showItems)
    {
        var fixture = CreateFixture();
        var dialog = new TagsDialogViewModel(
            fixture.Service, new CatalogUndoManager(fixture.Catalog), fixture.Catalog, fixture.Tags);
        if (showItems)
        {
            dialog.SelectedTag = dialog.Tags.Single(tag => tag.TagId == fixture.SciFiTagId);
            dialog.ShowItemsCommand.Execute(null);
            Assert.Single(dialog.FilterResults);
        }
        else
        {
            Assert.Empty(dialog.FilterResults);
        }

        var window = new TagsWindow { DataContext = dialog };
        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            var results = Assert.Single(window.GetVisualDescendants().OfType<ListBox>(),
                list => ReferenceEquals(list.ItemsSource, dialog.FilterResults));
            var buttons = window.GetVisualDescendants().OfType<Button>().ToArray();
            var show = Assert.Single(buttons, button => ReferenceEquals(button.Command, dialog.ShowItemsCommand));
            var open = Assert.Single(buttons, button => ReferenceEquals(button.Command, dialog.NavigateToSelectedCommand));
            var delete = Assert.Single(buttons, button => ReferenceEquals(button.Command, dialog.DeleteTagCommand));
            var close = Assert.Single(buttons, button => ReferenceEquals(button.Command, dialog.ConfirmCommand));
            var resultsOrigin = results.TranslatePoint(default, window)!.Value;
            var openOrigin = open.TranslatePoint(default, window)!.Value;
            var deleteOrigin = delete.TranslatePoint(default, window)!.Value;

            Assert.True(resultsOrigin.X + results.Bounds.Width < deleteOrigin.X);
            Assert.Equal(resultsOrigin.X + results.Bounds.Width, openOrigin.X + open.Bounds.Width);
            Assert.Equal(show.TranslatePoint(default, window)!.Value.X + show.Bounds.Width, openOrigin.X + open.Bounds.Width);
            Assert.True(openOrigin.Y >= resultsOrigin.Y + results.Bounds.Height);
            Assert.True(delete.Bounds.Height > 0);
            Assert.True(deleteOrigin.Y + delete.Bounds.Height < close.TranslatePoint(default, window)!.Value.Y);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void ManagerDialog_CreateRenameMergeDelete_Persist()
    {
        var fixture = CreateFixture();
        var undo = new CatalogUndoManager(fixture.Catalog);
        var dialog = new TagsDialogViewModel(
            fixture.Service, undo, fixture.Catalog, fixture.Tags);
        Assert.True(dialog.TagsAvailable);
        Assert.Equal(2, dialog.Tags.Count);

        dialog.NewTagName = "Noir";
        dialog.CreateTagCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        var noir = Assert.Single(dialog.Tags, tag => tag.Name == "Noir");

        dialog.SelectedTag = noir;
        Dispatcher.UIThread.RunJobs();
        dialog.RenameTo = "NeoNoir";
        dialog.RenameTagCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.Contains(dialog.Tags, tag => tag.Name == "NeoNoir");

        dialog.MergeTarget = dialog.Tags.Single(tag => tag.Name == "SciFi");
        dialog.MergeTagsCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.DoesNotContain(dialog.Tags, tag => tag.Name == "NeoNoir");

        dialog.SelectedTag = dialog.Tags.Single(tag => tag.Name == "Drama");
        Dispatcher.UIThread.RunJobs();
        dialog.DeleteTagCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.DoesNotContain(dialog.Tags, tag => tag.Name == "Drama");
        Assert.Empty(fixture.Service.GetEntryTagIds("drama"));

        using var second = new MainWindowViewModel(fixture.Repositories);
        Assert.Contains(fixture.Service.GetTags(), tag => tag.Name == "SciFi");
        _ = second;
    }

    [AvaloniaFact]
    public async Task ManagerDialog_EscapeClosesTheActualModalAndKeepsAppliedEdits()
    {
        var fixture = CreateFixture();
        var dialog = new TagsDialogViewModel(
            fixture.Service, new CatalogUndoManager(fixture.Catalog), fixture.Catalog, fixture.Tags);
        var owner = new Window();
        owner.Show();
        try
        {
            var window = new TagsWindow { DataContext = dialog };
            var result = window.ShowDialog<bool?>(owner);
            Dispatcher.UIThread.RunJobs();

            var close = window.GetVisualDescendants().OfType<Button>()
                .Single(button => ReferenceEquals(button.Command, dialog.ConfirmCommand));
            Assert.True(close.IsCancel);
            Assert.False(close.IsDefault);

            dialog.NewTagName = "Noir";
            dialog.CreateTagCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();
            Assert.Contains(fixture.Service.GetTags(), tag => tag.Name == "Noir");

            window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();

            Assert.True(result.IsCompleted);
            Assert.True(await result);
            Assert.Contains(fixture.Service.GetTags(), tag => tag.Name == "Noir");
        }
        finally
        {
            owner.Close();
        }
    }

    [AvaloniaFact]
    public void ManagerDialog_ShowItemsFindsExactTagAssignmentsAndNavigates()
    {
        var fixture = CreateFixture();
        var sciFiNoir = fixture.Service.CreateTag("SciFi Noir");
        fixture.Service.AssignTags(["odyssey"], [sciFiNoir.Id]);
        fixture.Service.AssignTags(["interstellar"], [sciFiNoir.Id]);
        CatalogDocument? navigated = null;
        var dialog = new TagsDialogViewModel(
            fixture.Service,
            new CatalogUndoManager(fixture.Catalog),
            fixture.Catalog,
            fixture.Tags,
            navigate: document => navigated = document);

        dialog.SelectedTag = dialog.Tags.Single(tag => tag.Name == "SciFi");
        Dispatcher.UIThread.RunJobs();
        dialog.ShowItemsCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();

        var match = Assert.Single(dialog.FilterResults);
        Assert.Equal("interstellar", match.Document.Id);
        Assert.Equal("Library / Movies / Sci-Fi / Interstellar.mkv", match.FullPath);
        Assert.Equal("Library / Movies / Sci-Fi", match.Context);
        Assert.Equal(LocalizationService.Current.Format(TextKeys.TagFilterMatchCount, 1, "SciFi"), dialog.StatusText);

        dialog.SelectedResult = match;
        Dispatcher.UIThread.RunJobs();
        dialog.NavigateToSelectedCommand.Execute(null);
        Assert.Equal("interstellar", navigated?.Id);
    }

    [AvaloniaFact]
    public void ManagerDialog_ShowItemsReturnsAllMatchesAndReportsFullCount()
    {
        var fixture = CreateFixture();
        var ids = Enumerable.Range(0, 1000).Select(i => $"tagged-{i:D4}").ToArray();
        foreach (var id in ids)
        {
            Save(fixture.Catalog, new CatalogDocument
            {
                Id = id,
                Name = id,
                ParentId = "scifi",
                Type = CatalogDocumentType.File,
                Properties = new PropertiesCollection()
            });
        }

        fixture.Service.AssignTags(ids, [fixture.SciFiTagId]);
        var dialog = new TagsDialogViewModel(
            fixture.Service, new CatalogUndoManager(fixture.Catalog), fixture.Catalog, fixture.Tags);
        dialog.SelectedTag = dialog.Tags.Single(tag => tag.TagId == fixture.SciFiTagId);

        dialog.ShowItemsCommand.Execute(null);

        Assert.Equal(1001, dialog.FilterResults.Count);
        Assert.Contains(dialog.FilterResults, result => result.Document.Id == ids[^1]);
        Assert.Equal(LocalizationService.Current.Format(TextKeys.TagFilterMatchCount, 1001, "SciFi"), dialog.StatusText);
    }

    [AvaloniaFact]
    public void ManagerDialog_ChangingTagSelectionClearsTheBoundMatchSummary()
    {
        var fixture = CreateFixture();
        var unused = fixture.Service.CreateTag("Unused");
        var dialog = new TagsDialogViewModel(
            fixture.Service, new CatalogUndoManager(fixture.Catalog), fixture.Catalog, fixture.Tags);
        var window = new TagsWindow { DataContext = dialog };
        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            var tagList = Assert.Single(window.GetVisualDescendants().OfType<ListBox>(),
                list => ReferenceEquals(list.ItemsSource, dialog.Tags));
            var first = dialog.Tags.Single(tag => tag.TagId == fixture.SciFiTagId);
            var second = dialog.Tags.Single(tag => tag.TagId == unused.Id);

            tagList.SelectedItem = first;
            dialog.ShowItemsCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();
            var summary = LocalizationService.Current.Format(TextKeys.TagFilterMatchCount, 1, first.Name);
            var footer = Assert.Single(window.GetVisualDescendants().OfType<TextBlock>(),
                text => text.Text == summary);

            tagList.SelectedItem = second;
            Dispatcher.UIThread.RunJobs();
            Assert.Same(second, dialog.SelectedTag);
            Assert.Empty(dialog.FilterResults);
            Assert.Equal(string.Empty, footer.Text);

            dialog.ShowItemsCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(LocalizationService.Current.Format(TextKeys.TagFilterMatchCount, 0, second.Name), footer.Text);

            tagList.SelectedItem = first;
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(string.Empty, footer.Text);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void PropertiesTab_AssignsWithoutTouchingOnCancel()
    {
        var fixture = CreateFixture();

        var dialog = new PropertiesDialogViewModel(
            "item:library:Interstellar.mkv",
            "Interstellar.mkv",
            string.Empty,
            string.Empty,
            new PropertiesCollection(),
            new PropertyValueLocalizer());
        dialog.InitializeTags(
            fixture.Service.GetTags().Select(tag => (tag.Id, tag.Name)),
            fixture.Service.GetEntryTagIds("interstellar"));

        Assert.True(dialog.HasTagsTab);
        var dramaRow = dialog.TagAssignments.Single(item => item.TagId == fixture.DramaTagId);
        Assert.False(dramaRow.IsAssigned);
        dramaRow.IsAssigned = true;

        Assert.Equal(
            [fixture.DramaTagId, fixture.SciFiTagId],
            dialog.GetAssignedTagIds().OrderBy(id => id, StringComparer.Ordinal));
        Assert.Equal([fixture.SciFiTagId], fixture.Service.GetEntryTagIds("interstellar"));
    }

    [AvaloniaFact]
    public void OpenTagsDialogCommand_RaisesRequestWithPopulatedDialog()
    {
        var fixture = CreateFixture();
        TagsDialogViewModel? dialog = null;
        fixture.ViewModel.TagsRequested += (_, args) => dialog = args.Dialog;

        SelectInFolder(fixture.ViewModel, "scifi", "Interstellar.mkv");
        fixture.ViewModel.OpenTagsDialogCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();

        Assert.NotNull(dialog);
        Assert.Equal(2, dialog.Tags.Count);
    }

    [AvaloniaFact]
    public void KeyboardEnter_OnTagMenuItem_TogglesAssignment()
    {
        var fixture = CreateFixture();
        SelectInFolder(fixture.ViewModel, "movies", "Drama");

        var menuItem = new MenuItem
        {
            Header = "Drama",
            Command = fixture.ViewModel.ToggleTagForEntriesCommand,
            CommandParameter = fixture.DramaTagId,
            IsEnabled = true
        };
        var menu = new Menu();
        menu.Items.Add(menuItem);
        var window = new Window { Width = 200, Height = 200, Content = menu };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        Assert.True(menuItem.Focus());
        Dispatcher.UIThread.RunJobs();
        Assert.Same(menuItem, window.FocusManager?.GetFocusedElement());
        Assert.Equal([fixture.DramaTagId], fixture.Service.GetEntryTagIds("drama"));

        window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, "\r");
        Dispatcher.UIThread.RunJobs();

        Assert.Empty(fixture.Service.GetEntryTagIds("drama"));

        window.Close();
    }

    [AvaloniaFact]
    public async Task ManagerDialog_DeleteTagAsksForConfirmationAndDeletesOnYes()
    {
        var fixture = CreateFixture();
        var dialog = new TagsDialogViewModel(
            fixture.Service, new CatalogUndoManager(fixture.Catalog), fixture.Catalog, fixture.Tags);
        dialog.SelectedTag = dialog.Tags.Single(tag => tag.Name == "Drama");
        var confirmations = new List<(string Title, string Question)>();
        dialog.SetDeleteConfirmation((title, question) =>
        {
            confirmations.Add((title, question));
            return Task.FromResult(true);
        });

        await dialog.DeleteTagCommand.ExecuteAsync(null);

        var confirmation = Assert.Single(confirmations);
        Assert.Equal(LocalizationService.Current.Get(TextKeys.DeleteTagTitle), confirmation.Title);
        Assert.Equal(
            LocalizationService.Current.Format(TextKeys.DeleteTagInUseConfirm, "Drama", 1),
            confirmation.Question);
        Assert.DoesNotContain(dialog.Tags, tag => tag.Name == "Drama");
        Assert.Empty(fixture.Service.GetEntryTagIds("drama"));
        Assert.Equal(
            LocalizationService.Current.Format(TextKeys.TagDeleted, "Drama"),
            dialog.StatusText);
    }

    [AvaloniaTheory]
    [InlineData(QuestionResult.No)]
    [InlineData(QuestionResult.Cancel)]
    public async Task ManagerDialog_DeleteTagKeepsDataWhenConfirmationDeclines(QuestionResult answer)
    {
        var fixture = CreateFixture();
        var dialog = new TagsDialogViewModel(
            fixture.Service, new CatalogUndoManager(fixture.Catalog), fixture.Catalog, fixture.Tags);
        dialog.SelectedTag = dialog.Tags.Single(tag => tag.Name == "SciFi");
        var statusBefore = dialog.StatusText;
        var confirmations = new List<(string Title, string Question)>();
        dialog.SetDeleteConfirmation((title, question) =>
        {
            confirmations.Add((title, question));
            return Task.FromResult(answer == QuestionResult.Yes);
        });

        await dialog.DeleteTagCommand.ExecuteAsync(null);

        var confirmation = Assert.Single(confirmations);
        Assert.Contains("SciFi", confirmation.Question, StringComparison.Ordinal);
        Assert.Contains("1", confirmation.Question, StringComparison.Ordinal);
        Assert.Equal(2, dialog.Tags.Count);
        Assert.Contains(fixture.Service.GetTags(), tag => tag.Name == "SciFi");
        Assert.Contains(fixture.SciFiTagId, fixture.Service.GetEntryTagIds("interstellar"));
        Assert.Equal(statusBefore, dialog.StatusText);
    }

    [AvaloniaFact]
    public async Task ManagerDialog_DeleteUnusedTagUsesThePlainConfirmation()
    {
        var fixture = CreateFixture();
        var dialog = new TagsDialogViewModel(
            fixture.Service, new CatalogUndoManager(fixture.Catalog), fixture.Catalog, fixture.Tags);
        dialog.NewTagName = "Noir";
        dialog.CreateTagCommand.Execute(null);
        dialog.SelectedTag = dialog.Tags.Single(tag => tag.Name == "Noir");
        var confirmations = new List<(string Title, string Question)>();
        dialog.SetDeleteConfirmation((title, question) =>
        {
            confirmations.Add((title, question));
            return Task.FromResult(true);
        });

        await dialog.DeleteTagCommand.ExecuteAsync(null);

        var confirmation = Assert.Single(confirmations);
        Assert.Equal(
            LocalizationService.Current.Format(TextKeys.DeleteTagConfirm, "Noir"),
            confirmation.Question);
        Assert.DoesNotContain(dialog.Tags, tag => tag.Name == "Noir");
    }
}

