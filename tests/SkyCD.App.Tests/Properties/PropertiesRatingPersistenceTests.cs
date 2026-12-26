using SkyCD.Core.Catalog.Persistence;
using KnownPropertyKeys = SkyCD.SDK.Database.Catalog.Properties.KnownPropertyKeys;
using System.Linq;
using System.Threading.Tasks;
using DryIoc;
using SkyCD.Database.CouchbaseLite;
using SkyCD.Core.DependencyInjection;
using SkyCD.Documents;
using SkyCD.Documents.Enum;
using SkyCD.Documents.Repository;
using SkyCD.Presentation.ViewModels;
using SkyCD.TestSupport;
using Xunit;

namespace SkyCD.App.Tests;

public sealed class PropertiesRatingPersistenceTests
{
    [Fact]
    public async Task ConfirmRating_PersistsStarsSupportsUndoAndRemovesClearedRating()
    {
        using var sandbox = new AppDataSandbox();
        using var container = new Container();
        new CouchbaseServiceRegistrator().RegisterServices(container);
        var repositories = container.Resolve<RepositoryManager>();
        var repository = Assert.IsType<CatalogDocumentRepository>(repositories.For<CatalogDocument>());
        repository.Save("root", new CatalogDocument
        {
            Id = "root",
            Name = "Root",
            Type = CatalogDocumentType.Folder
        });
        repository.Save("file", new CatalogDocument
        {
            Id = "file",
            ParentId = "root",
            Name = "File.txt",
            Type = CatalogDocumentType.File,
            Properties = { ["Owner"] = "Alex" }
        });
        using var catalog = new MainWindowViewModel(repositories);
        PropertiesDialogRequestedEventArgs? request = null;
        catalog.PropertiesRequested += (_, args) => request = args;

        void EditRating(int previous, int next, bool accepted = true)
        {
            catalog.SelectedBrowserItem = catalog.BrowserItems.Single(item => item.Id == "file");
            request = null;
            catalog.OpenPropertiesCommand.Execute(null);
            var edit = Assert.IsType<PropertiesDialogRequestedEventArgs>(request);
            Assert.Equal(previous, edit.Dialog.Rating);
            edit.Dialog.Rating = next;
            edit.Complete(accepted, edit.Dialog.Comments);
        }

        EditRating(0, 4);
        Assert.Equal("4", repository.Get("file")!.Properties[KnownPropertyKeys.Rating]);
        Assert.True(catalog.IsDirtyDocument);

        EditRating(4, 2, accepted: false);
        Assert.Equal("4", repository.Get("file")!.Properties[KnownPropertyKeys.Rating]);

        EditRating(4, 2);
        Assert.Equal("2", repository.Get("file")!.Properties[KnownPropertyKeys.Rating]);
        await catalog.UndoCommand.ExecuteAsync(null);
        Assert.Equal("4", repository.Get("file")!.Properties[KnownPropertyKeys.Rating]);

        EditRating(4, 0);
        var cleared = repository.Get("file")!;
        Assert.False(cleared.Properties.ContainsKey(KnownPropertyKeys.Rating));
        Assert.Equal("Alex", cleared.Properties["Owner"]);
        await catalog.UndoCommand.ExecuteAsync(null);
        Assert.Equal("4", repository.Get("file")!.Properties[KnownPropertyKeys.Rating]);
    }
}
