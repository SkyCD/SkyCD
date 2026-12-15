using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using SkyCD.Documents;
using SkyCD.Documents.Enum;
using SkyCD.Presentation.MediaCache;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Capabilities.Media;
using SkyCD.UI.Controls.Preview;
using Xunit;

namespace SkyCD.App.Tests;

public sealed class MainWindowPreviewPaneTests
{
    private const string MediaRootId = "media-root";
    private const string TrackId = "file-track-1";

    private static readonly CatalogDocument[] Catalog =
    [
        new() { Id = MediaRootId, Name = "Mixtape", Type = CatalogDocumentType.Media },
        new()
        {
            Id = TrackId,
            ParentId = MediaRootId,
            Name = "track.mp3",
            Type = CatalogDocumentType.File,
            Size = 64
        },
        new()
        {
            Id = "file-plain-1",
            ParentId = MediaRootId,
            Name = "readme.txt",
            Type = CatalogDocumentType.File,
            Size = 12
        }
    ];

    [Theory]
    [InlineData(null)]
    [InlineData("edited comment")]
    public void Properties_ShowsCapturedFieldsEvenWithoutPreviewContent(string? editedComment)
    {
        var track = TrackWithComment(editedComment ?? "captured comment");

        var catalog = Catalog.Select(document => document.Id == TrackId ? track : document).ToArray();
        using var viewModel = MainWindowViewModel.CreateForInMemoryCatalog(catalog);
        viewModel.SelectedTreeNode = viewModel.TreeNodes.Single(node => node.Key == MediaRootId);
        viewModel.SelectedBrowserItem = track;
        PropertiesDialogViewModel? requestedDialog = null;
        viewModel.PropertiesRequested += (_, args) => requestedDialog = args.Dialog;

        Assert.True(viewModel.OpenPropertiesCommand.CanExecute(null));
        viewModel.OpenPropertiesCommand.Execute(null);

        using var dialog = Assert.IsType<PropertiesDialogViewModel>(requestedDialog);
        var preview = Assert.IsType<EntryPreviewViewModel>(dialog.Preview);
        Assert.Equal(MediaPreviewState.Ready, preview.State);
        Assert.False(preview.HasPreview);
        Assert.True(dialog.HasInfoTab);
        var field = Assert.Single(preview.Fields);
        var row = Assert.Single(dialog.InfoRows, row => row.Key.Equals(field.Label, StringComparison.OrdinalIgnoreCase));
        Assert.Equal(editedComment ?? "captured comment", row.Value);
        Assert.True(row.IsCopyable);
        Assert.Equal(field.Hint, row.Hint);
        var savedProperties = dialog.GetProperties();
        Assert.Equal(editedComment ?? "captured comment", savedProperties.GetValueOrDefault("comments"));
    }

    [Fact]
    public async Task FindDialog_SearchesCapturedMetadataThroughTheGenericFieldProvider()
    {
        var documents = Catalog.Select(document => document.Id == TrackId ? TrackWithComment("captured comment") : document).ToArray();
        using var viewModel = MainWindowViewModel.CreateForInMemoryCatalog(documents);
        using var find = viewModel.CreateCatalogFindDialogViewModel();

        find.Query = "captured comment";
        await find.SearchCommand.ExecuteAsync(null);

        var match = Assert.Single(find.Results);
        Assert.Equal(TrackId, match.Document.Id);
        Assert.Equal("comments", match.MatchedField);
    }

    [Fact]
    public void BrowserThumbnailProvider_IsAlwaysAvailableToTheList()
    {
        using var viewModel = MainWindowViewModel.CreateForInMemoryCatalog(Catalog);

        Assert.NotNull(viewModel.BrowserThumbnailProvider);
        Assert.IsType<CatalogThumbnailProvider>(viewModel.BrowserThumbnailProvider);
    }

    [Fact]
    public void Selection_ResolvesStoredPropertiesSynchronously()
    {
        using var preview = new EntryPreviewViewModel(new MediaPreviewResolver());

        // Show is fire-and-forget from the UI thread. The store read has to be finished when it returns,
        // otherwise a background query can still be running after the catalog database is closed.
        preview.Show(Catalog.Single(document => document.Id == TrackId));

        Assert.NotEqual(MediaPreviewState.Loading, preview.State);
        Assert.Equal(TrackId, preview.CurrentSnapshot?.EntryId);
    }

    [Fact]
    public void EntryWithoutMetadata_ResolvesSynchronously()
    {
        using var preview = new EntryPreviewViewModel(new MediaPreviewResolver());

        preview.Show(Catalog.Single(document => document.Id == "file-plain-1"));

        Assert.Equal(MediaPreviewState.Unavailable, preview.State);
        Assert.NotNull(preview.CurrentSnapshot);
    }

    [Fact]
    public async Task ThumbnailRequestsWithoutAnImageCompleteSynchronously()
    {
        var resolver = new MediaPreviewResolver();
        using var images = new MediaPreviewImageService(resolver);
        var provider = new CatalogThumbnailProvider(resolver, images);

        var request = provider.GetThumbnailAsync(Catalog.Single(document => document.Id == TrackId), default);

        // Already completed means the store was read on this thread and nothing is queued against it.
        Assert.True(request.IsCompleted);
        Assert.Null(await request);
    }

    private static CatalogDocument TrackWithComment(string comment)
    {
        var track = Catalog.Single(document => document.Id == TrackId).WithName("track.mp3");
        track.Properties["comments"] = comment;
        return track;
    }
}
