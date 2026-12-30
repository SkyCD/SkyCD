using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Core.Catalog.Persistence;
using SkyCD.Core.Catalog.Writing;
using SkyCD.Core.Catalog.Exceptions;
using SkyCD.Database.CouchbaseLite;
using SkyCD.Documents;
using SkyCD.Documents.Enum;
using SkyCD.Documents.Repository;
using SkyCD.Plugin.Host.Catalog;
using SkyCD.Plugin.Host.Menu;
using SkyCD.Plugin.Runtime.Security;
using SkyCD.Presentation.Catalog;
using SkyCD.Presentation.ViewModels;

using SkyCD.SDK.UI.Menu;
using SkyCD.SDK.Database.Catalog.Queries;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.Database.Catalog.Items;
using SkyCD.TestSupport;
using Xunit;
using DocumentProperties = SkyCD.Documents.Collections.PropertiesCollection;
using LoanModel = SkyCD.App.Tests.GenericCatalogPropertyModelTests.LoanModel;

namespace SkyCD.App.Tests;

public sealed class CatalogItemSaveTests : IDisposable
{
    private const string LoanKey = "plugin.loan";
    private const string NoteKey = "plugin.note";
    private const string HiddenKey = "plugin.password";

    public CatalogItemSaveTests()
    {
        CatalogPropertyModelRegistry.SetPluginModels([], []);
    }

    public void Dispose()
    {
        CatalogPropertyModelRegistry.SetPluginModels([], []);
        CatalogPropertyProtection.CatalogPassword = null;
        CatalogPropertyProtection.DefaultPassword = null;
        CatalogPropertyProtection.NextSavePassword = null;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DisplayedCatalogTransactionPublishesItemAndPropertyChangesTogether(bool commit)
    {
        using var workspace = new TestWorkspace();
        using var manager = new DatabaseManager();
        using var connection = manager.Connect("default", workspace.Root);
        var repositories = new RepositoryManager(manager);
        var entries = (CatalogDocumentRepository)repositories.For<CatalogDocument>();
        using var viewModel = MainWindowViewModel.CreateNewCatalog(repositories);
        var state = new OpenCatalogState();
        viewModel.AttachOpenCatalogState(state);
        entries.Save("entry", new CatalogDocument { Id = "entry", Name = "Entry", Type = CatalogDocumentType.Media });
        state.HasUnsavedChanges = false;
        using var host = new CatalogServiceHost(state, () => viewModel, (_, exception) => throw exception);
        var catalogs = host.ForPlugin("transaction-test");
        using var catalog = catalogs.Active;
        using var observer = catalogs.Active;
        var observerQuery = observer.Items.Where(item => item.Id == "entry");
        var query = catalog.Items.Where(item => item.Id == "entry");
        var item = Assert.Single(query);
        var cleanedUp = false;

        var transaction = catalog.Items.InTransactionAsync(async token =>
        {
            await Task.Yield();
            item.Properties[NoteKey] = "Item note";
            await item.SaveAsync(token);
            Assert.Equal(1, await query.ExecuteUpdateAsync(
                setters => setters.SetProperty(entry => entry.Properties["plugin.flag"], "yes"), token));
            catalog.Properties[NoteKey] = "Catalog note";
            await catalog.SaveAsync(token);

            var saved = Assert.Single(query);
            Assert.Equal("Item note", saved.Properties[NoteKey]);
            Assert.Equal("yes", saved.Properties["plugin.flag"]);
            Assert.Equal("Catalog note", catalog.Properties[NoteKey]);
            Assert.Throws<InvalidOperationException>(() => observerQuery.ToArray());
            Assert.False(state.HasUnsavedChanges);
            if (!commit) throw new InvalidOperationException("Roll back the catalog.");
            return query.Count();
        }, onRollback: () =>
        {
            var restored = Assert.Single(observerQuery);
            Assert.False(restored.Properties.ContainsKey(NoteKey));
            Assert.False(restored.Properties.ContainsKey("plugin.flag"));
            Assert.False(observer.Properties.ContainsKey(NoteKey));
            Assert.False(catalog.Properties.ContainsKey(NoteKey));
            cleanedUp = true;
            return Task.CompletedTask;
        });

        if (commit)
        {
            Assert.Equal(1, await transaction.WaitAsync(TimeSpan.FromSeconds(10)));
            Assert.Equal("Item note", Assert.Single(observerQuery).Properties[NoteKey]);
            Assert.Equal("Catalog note", observer.Properties[NoteKey]);
            Assert.True(state.HasUnsavedChanges);
            Assert.False(cleanedUp);
        }
        else
        {
            var failure = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                transaction.WaitAsync(TimeSpan.FromSeconds(10)));
            Assert.Equal("Roll back the catalog.", failure.Message);
            Assert.False(state.HasUnsavedChanges);
            Assert.True(cleanedUp);

            // The same edited record can retry after rollback.
            await item.SaveAsync();
            Assert.Equal("Item note", Assert.Single(observerQuery).Properties[NoteKey]);
        }
    }

    [Fact]
    public async Task PropertiesTransactionUndoPreservesTypedModelStorageFields()
    {
        CatalogPropertyModelRegistry.SetPluginModels([new(LoanKey, typeof(LoanModel))]);
        using var workspace = new TestWorkspace();
        using var manager = new DatabaseManager();
        using var connection = manager.Connect("default", workspace.Root);
        var repositories = new RepositoryManager(manager);
        var entries = (CatalogDocumentRepository)repositories.For<CatalogDocument>();
        using var viewModel = MainWindowViewModel.CreateNewCatalog(repositories);
        var state = new OpenCatalogState();
        viewModel.AttachOpenCatalogState(state);
        entries.Save("entry", new CatalogDocument
        {
            Id = "entry",
            Name = "Entry",
            Type = CatalogDocumentType.Media,
            Properties = new DocumentProperties { [LoanKey] = RawLoan("Alice", "2026-01-01", "secret") }
        });
        using var host = new CatalogServiceHost(state, () => viewModel, (_, exception) => throw exception);
        using var catalog = host.ForPlugin("item-save-test").Active;
        var item = Assert.Single(catalog.Items.Where(record => record.Id == "entry").ToList());
        var undo = viewModel.UndoManager!;
        var transaction = new PropertiesEditTransaction(undo, "Properties");
        Assert.True(await transaction.CommitAsync(async () =>
        {
            item.Properties[LoanKey] = new LoanModel { Borrower = "Bob", Since = "2026-02-02", Secret = "secret" };
            await item.SaveAsync();
            return true;
        }));

        Assert.Equal(1, undo.History.UndoCount);
        await undo.UndoAsync();
        AssertModel("Alice");
        await undo.RedoAsync();
        AssertModel("Bob");

        void AssertModel(string borrower)
        {
            var properties = entries.Get("entry")!.Properties;
            Assert.Equal(borrower, Assert.IsType<LoanModel>(properties[LoanKey]).Borrower);
            Assert.True(properties.TryGetOriginalStoredValue(LoanKey, out var baseline));
            Assert.Equal("keep", Assert.IsType<Dictionary<string, object?>>(baseline)["legacyExtra"]);
        }
    }

    [Fact]
    public async Task DisplayedCatalogItemSaveWritesChangesAndPreservesOtherValues()
    {
        CatalogPropertyModelRegistry.SetPluginModels([new(LoanKey, typeof(LoanModel))]);
        using var workspace = new TestWorkspace();
        using var manager = new DatabaseManager();
        using var connection = manager.Connect("default", workspace.Root);
        var repositories = new RepositoryManager(manager);
        var entries = (CatalogDocumentRepository)repositories.For<CatalogDocument>();
        using var viewModel = MainWindowViewModel.CreateNewCatalog(repositories);
        var state = new OpenCatalogState();
        viewModel.AttachOpenCatalogState(state);
        entries.Save("entry", new CatalogDocument
        {
            Id = "entry",
            Name = "Entry",
            Type = CatalogDocumentType.Media,
            Properties = new DocumentProperties(new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                [LoanKey] = RawLoan("Alice", "2026-01-01", "top-secret"),
                [NoteKey] = "initial",
                ["plugin.unregistered"] = new Dictionary<string, object?> { ["value"] = 5L },
                ["LegacyKey"] = "legacy",
                [SkyCD.SDK.Database.Catalog.Properties.KnownPropertyKeys.FullName] = "/media/entry.mkv"
            })
        });
        using var host = new CatalogServiceHost(state, () => viewModel, (_, exception) => throw exception);
        using var catalog = host.ForPlugin("item-save-test").Active;
        var item = Assert.Single(catalog.Items.Where(record => record.Id == "entry").ToList());
        Assert.IsAssignableFrom<ICatalogObject>(item);
        var loan = Assert.IsType<LoanModel>(item.Properties[LoanKey]);
        Assert.Equal("Alice", loan.Borrower);
        Assert.Equal("top-secret", loan.Secret);

        item.Properties[LoanKey] = new LoanModel
        {
            Borrower = "Bob",
            Since = "2026-02-02",
            Secret = "top-secret"
        };
        item.Properties[NoteKey] = "updated";
        item.Properties.Remove("plugin.unregistered");
        await item.SaveAsync();

        entries.InvalidateSnapshot();
        var stored = entries.Get("entry")!;
        var storedLoan = Assert.IsType<LoanModel>(stored.Properties[LoanKey]);
        Assert.Equal("Bob", storedLoan.Borrower);
        Assert.Equal("2026-02-02", storedLoan.Since);
        Assert.Equal("top-secret", storedLoan.Secret);
        Assert.Equal("updated", stored.Properties[NoteKey]);
        Assert.False(stored.Properties.ContainsKey("plugin.unregistered"));
        Assert.Equal("legacy", stored.Properties["LegacyKey"]);
        Assert.Equal("/media/entry.mkv",
            stored.Properties[SkyCD.SDK.Database.Catalog.Properties.KnownPropertyKeys.FullName]);
        Assert.True(stored.Properties.TryGetOriginalStoredValue(LoanKey, out var loanBaseline));
        Assert.Equal("keep", Assert.IsType<Dictionary<string, object?>>(loanBaseline)["legacyExtra"]);
        using (var raw = entries.Collection.GetDocument("entry"))
        {
            var graph = Assert.IsType<Dictionary<string, object?>>(
                CatalogItemProjection.NormalizeStorageContainers(
                    raw!.GetDictionary(nameof(CatalogDocument.Properties))!.GetValue(LoanKey), 0));
            Assert.Equal("keep", graph["legacyExtra"]);
        }

        item.Properties[NoteKey] = "final";
        await item.SaveAsync();

        entries.InvalidateSnapshot();
        stored = entries.Get("entry")!;
        var finalLoan = Assert.IsType<LoanModel>(stored.Properties[LoanKey]);
        Assert.Equal("Bob", finalLoan.Borrower);
        Assert.Equal("final", stored.Properties[NoteKey]);
        Assert.Equal("legacy", stored.Properties["LegacyKey"]);
        Assert.Equal("/media/entry.mkv",
            stored.Properties[SkyCD.SDK.Database.Catalog.Properties.KnownPropertyKeys.FullName]);
    }

    [Fact]
    public async Task DisplayedCatalogItemSaveRequiresPasswordForPlaintextSecretsAndPreservesHiddenSecrets()
    {
        CatalogPropertyModelRegistry.SetPluginModels([new(LoanKey, typeof(LoanModel))]);
        CatalogPropertyProtection.DefaultPassword = "test-password";
        var protectedHidden = CatalogPropertyProtection.Protect(HiddenKey, "hidden-value");
        using var workspace = new TestWorkspace();
        using var manager = new DatabaseManager();
        using var connection = manager.Connect("default", workspace.Root);
        var repositories = new RepositoryManager(manager);
        var entries = (CatalogDocumentRepository)repositories.For<CatalogDocument>();
        using var viewModel = MainWindowViewModel.CreateNewCatalog(repositories);
        var state = new OpenCatalogState();
        viewModel.AttachOpenCatalogState(state);
        entries.Save("entry", new CatalogDocument
        {
            Id = "entry",
            Name = "Entry",
            Type = CatalogDocumentType.Media,
            Properties = new DocumentProperties(new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                [LoanKey] = RawLoan("Alice", "2026-01-01", "old-secret"),
                [HiddenKey] = protectedHidden,
                [NoteKey] = "initial"
            })
        });
        var allowPassword = false;
        var passwordRequests = 0;
        IReadOnlySet<string> SecretNames() => new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            LoanKey + ".secret",
            HiddenKey
        };
        using var host = new CatalogServiceHost(state, () => viewModel, (_, exception) => throw exception,
            resolveSecretNames: SecretNames,
            ensurePassword: () =>
            {
                passwordRequests++;
                return Task.FromResult(allowPassword);
            });
        using var catalog = host.ForPlugin("item-save-secret-test").Active;
        var item = Assert.Single(catalog.Items.Where(record => record.Id == "entry").ToList());
        Assert.False(item.Properties.ContainsKey(HiddenKey));
        item.Properties[LoanKey] = new LoanModel
        {
            Borrower = "Bob",
            Since = "2026-02-02",
            Secret = "new-secret"
        };

        await item.SaveAsync();

        Assert.Equal(1, passwordRequests);
        entries.InvalidateSnapshot();
        var stored = entries.Get("entry")!;
        Assert.Equal("Alice", Assert.IsType<LoanModel>(stored.Properties[LoanKey]).Borrower);
        Assert.Equal(protectedHidden, stored.Properties[HiddenKey]);
        Assert.Equal("initial", stored.Properties[NoteKey]);

        allowPassword = true;
        item.Properties[NoteKey] = "updated";
        await item.SaveAsync();

        entries.InvalidateSnapshot();
        stored = entries.Get("entry")!;
        var storedLoan = Assert.IsType<LoanModel>(stored.Properties[LoanKey]);
        Assert.Equal("Bob", storedLoan.Borrower);
        Assert.Equal("new-secret", storedLoan.Secret);
        Assert.Equal(protectedHidden, stored.Properties[HiddenKey]);
        Assert.Equal("updated", stored.Properties[NoteKey]);
    }

    [Fact]
    public async Task DisplayedCatalogItemSaveRejectsInvalidProtectedAndStaleOrDisposedAccess()
    {
        using var workspace = new TestWorkspace();
        using var manager = new DatabaseManager();
        using var connection = manager.Connect("default", workspace.Root);
        var repositories = new RepositoryManager(manager);
        var entries = (CatalogDocumentRepository)repositories.For<CatalogDocument>();
        using var viewModel = MainWindowViewModel.CreateNewCatalog(repositories);
        var state = new OpenCatalogState();
        viewModel.AttachOpenCatalogState(state);
        entries.Save("entry", new CatalogDocument
        {
            Id = "entry",
            Name = "Entry",
            Type = CatalogDocumentType.Media,
            Properties = new DocumentProperties(new Dictionary<string, object?> { [NoteKey] = "initial" })
        });
        using var host = new CatalogServiceHost(state, () => viewModel, (_, exception) => throw exception);
        using var catalog = host.ForPlugin("item-save-validation-test").Active;
        var item = Assert.Single(catalog.Items.Where(record => record.Id == "entry").ToList());

        item.Properties["BadName"] = "value";
        await Assert.ThrowsAsync<ArgumentException>(() => item.SaveAsync());
        item.Properties.Remove("BadName");
        item.Properties[SkyCD.SDK.Database.Catalog.Properties.KnownPropertyKeys.FullName] = "/protected";
        await Assert.ThrowsAsync<ArgumentException>(() => item.SaveAsync());
        item.Properties.Remove(SkyCD.SDK.Database.Catalog.Properties.KnownPropertyKeys.FullName);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        item.Properties[NoteKey] = "cancelled";
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => item.SaveAsync(cancellation.Token));

        entries.InvalidateSnapshot();
        Assert.Equal("initial", entries.Get("entry")!.Properties[NoteKey]);

        item.Properties[NoteKey] = "stale";
        var disposedItem = Assert.Single(catalog.Items.Where(record => record.Id == "entry").ToList());
        state.AdvanceGeneration();
        await Assert.ThrowsAsync<CatalogSaveSourceChangedException>(() => item.SaveAsync());

        disposedItem.Properties[NoteKey] = "disposed";
        catalog.Dispose();
        await Assert.ThrowsAsync<ObjectDisposedException>(() => disposedItem.SaveAsync());
        entries.InvalidateSnapshot();
        Assert.Equal("initial", entries.Get("entry")!.Properties[NoteKey]);
    }

    [Fact]
    public async Task IndependentAndTemporaryCatalogItemsSaveProperties()
    {
        CatalogPropertyModelRegistry.SetPluginModels([new(LoanKey, typeof(LoanModel))]);
        using var workspace = new TestWorkspace();
        using var manager = new DatabaseManager();
        using var connection = manager.Connect("default", workspace.Root);
        var repositories = new RepositoryManager(manager);
        var entries = (CatalogDocumentRepository)repositories.For<CatalogDocument>();
        entries.Save("library", new CatalogDocument
        {
            Id = "library",
            Name = "Library",
            Type = CatalogDocumentType.Folder
        });
        var state = new OpenCatalogState();
        state.Attach(entries);
        using var host = new CatalogServiceHost(state, () => throw new InvalidOperationException(),
            (_, exception) => throw exception, catalogDatabases: manager);
        var service = host.ForPlugin("item-save-independent-test");

        using (var independent = service["backup"]!)
        {
            var repository = (CatalogDocumentRepository)((IndependentCatalog)independent)
                .Repositories.For<CatalogDocument>();
            repository.Save("entry", new CatalogDocument
            {
                Id = "entry",
                Name = "Entry",
                Type = CatalogDocumentType.Media,
                Properties = new DocumentProperties(new Dictionary<string, object?>(StringComparer.Ordinal)
                {
                    [LoanKey] = RawLoan("Alice", "2026-01-01", "secret"),
                    [NoteKey] = "initial",
                    [SkyCD.SDK.Database.Catalog.Properties.KnownPropertyKeys.FullName] = "/media/entry.mkv"
                })
            });
            repository.InvalidateSnapshot();
            var item = Assert.Single(independent.Items.Where(record => record.Id == "entry").ToList());
            item.Properties[LoanKey] = new LoanModel
            {
                Borrower = "Bob",
                Since = "2026-02-02",
                Secret = "secret"
            };
            item.Properties[NoteKey] = "updated";
            await item.SaveAsync();

            repository.InvalidateSnapshot();
            var stored = repository.Get("entry")!;
            Assert.Equal("Bob", Assert.IsType<LoanModel>(stored.Properties[LoanKey]).Borrower);
            Assert.Equal("updated", stored.Properties[NoteKey]);
            Assert.Equal("/media/entry.mkv",
                stored.Properties[SkyCD.SDK.Database.Catalog.Properties.KnownPropertyKeys.FullName]);
            Assert.True(stored.Properties.TryGetOriginalStoredValue(LoanKey, out var baseline));
            Assert.Equal("keep", Assert.IsType<Dictionary<string, object?>>(baseline)["legacyExtra"]);

            independent.Dispose();
            item.Properties[NoteKey] = "after-dispose";
            await Assert.ThrowsAsync<ObjectDisposedException>(() => item.SaveAsync());
        }

        using var temporary = service.CreateTemporary();
        await temporary.Items.ReplaceAsync(new[]
        {
            new CatalogItem("entry", "Entry", CatalogItemKind.Media)
            {
                Properties = new SkyCD.SDK.Database.Catalog.Properties.PropertiesCollection
                {
                    [NoteKey] = "initial"
                }
            }
        }.ToAsyncEnumerable());
        var temporaryItem = Assert.Single(temporary.Items.Where(record => record.Id == "entry").ToList());
        temporaryItem.Properties[NoteKey] = "updated";
        await temporaryItem.SaveAsync();
        var temporaryStored = Assert.Single(temporary.Items.Where(record => record.Id == "entry").ToList());
        Assert.Equal("updated", temporaryStored.Properties[NoteKey]);
    }

    [Fact]
    public async Task FeatureCommandItemSavePersistsThroughCatalogItemContract()
    {
        using var workspace = new TestWorkspace();
        using var manager = new DatabaseManager();
        using var connection = manager.Connect("default", workspace.Root);
        var repositories = new RepositoryManager(manager);
        var entries = (CatalogDocumentRepository)repositories.For<CatalogDocument>();
        entries.Save("library", new CatalogDocument
        {
            Id = "library",
            Name = "Library",
            Type = CatalogDocumentType.Folder,
            ChildrenCount = 1
        });
        entries.Save("movies", new CatalogDocument
        {
            Id = "movies",
            Name = "Movies",
            ParentId = "library",
            Type = CatalogDocumentType.Folder,
            ChildrenCount = 1
        });
        entries.Save("entry", new CatalogDocument
        {
            Id = "entry",
            Name = "Entry.mkv",
            ParentId = "movies",
            Type = CatalogDocumentType.Media,
            Size = 10,
            Properties = new DocumentProperties(new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                [NoteKey] = "initial",
                [SkyCD.SDK.Database.Catalog.Properties.KnownPropertyKeys.FullName] = "/media/entry.mkv"
            })
        });
        using var viewModel = MainWindowViewModel.CreateForRepository(entries);
        var state = new OpenCatalogState();
        using var host = new CatalogServiceHost(state, () => viewModel, (_, exception) => throw exception);
        viewModel.AttachOpenCatalogState(state, host);
        var plugin = new SavingFeaturePlugin();
        viewModel.RefreshPluginMenuServices(new MenuExtensionManager([plugin]));
        viewModel.RefreshCatalogFeatureServices(new CatalogFeatureExtensionManager([plugin]));
        viewModel.SelectedTreeNode = viewModel.TreeNodes[0].Children.Single(node => node.Key == "movies");
        viewModel.SelectedBrowserItem = viewModel.BrowserItems.First();
        var command = Assert.Single(viewModel.BrowserContextMenuItems, item => item.Key == "test.save");
        Assert.True(command.IsEnabled);

        await viewModel.ExecutePluginMenuCommandAsync(command.Key!, fromContextMenu: true);

        Assert.Same(plugin.ExecutedEntry, plugin.SavedEntry);
        Assert.NotNull(plugin.ExecutedEntry);
        entries.InvalidateSnapshot();
        var stored = entries.Get("entry")!;
        Assert.Equal("from-feature", stored.Properties[NoteKey]);
        Assert.Equal("/media/entry.mkv",
            stored.Properties[SkyCD.SDK.Database.Catalog.Properties.KnownPropertyKeys.FullName]);
    }

    [Fact]
    public void CatalogFileNameAndFormatTrackBackingFileAndAreNullWithoutOne()
    {
        using var workspace = new TestWorkspace();
        using var manager = new DatabaseManager();
        using var connection = manager.Connect("default", workspace.Root);
        var repositories = new RepositoryManager(manager);
        var entries = (CatalogDocumentRepository)repositories.For<CatalogDocument>();
        entries.Save("entry", new CatalogDocument
        {
            Id = "entry",
            Name = "Entry",
            Type = CatalogDocumentType.Media
        });
        using var viewModel = MainWindowViewModel.CreateNewCatalog(repositories);
        var state = new OpenCatalogState();
        viewModel.AttachOpenCatalogState(state);
        using var host = new CatalogServiceHost(state, () => viewModel, (_, exception) => throw exception,
            catalogDatabases: manager);
        var service = host.ForPlugin("catalog-file-name-test");
        using var catalog = service.Active;

        Assert.Null(catalog.FileName);
        Assert.Null(catalog.FileFormatId);
        viewModel.CompleteSaveCatalog("/catalogs/media.scd", "legacy-scd");
        Assert.Equal("media.scd", catalog.FileName);
        Assert.Equal("legacy-scd", catalog.FileFormatId);
        viewModel.CurrentCatalogPath = @"D:\archive\renamed.scd";
        Assert.Equal("renamed.scd", catalog.FileName);
        Assert.Null(catalog.FileFormatId);
        viewModel.CompleteSaveCatalogAs(@"D:\archive\renamed.scd", "json");
        Assert.Equal("json", catalog.FileFormatId);
        viewModel.CurrentCatalogPath = null;
        Assert.Null(catalog.FileName);
        Assert.Null(catalog.FileFormatId);

        using var temporary = service.CreateTemporary();
        Assert.Null(temporary.FileName);
        Assert.Null(temporary.FileFormatId);
        Assert.False(temporary.HasUnsavedChanges);
        using var independent = service["backup"]!;
        Assert.Null(independent.FileName);
        Assert.Null(independent.FileFormatId);
        Assert.False(independent.HasUnsavedChanges);

        catalog.Dispose();
        Assert.Throws<ObjectDisposedException>(() => _ = catalog.FileName);
        Assert.Throws<ObjectDisposedException>(() => _ = catalog.FileFormatId);
    }

    [Fact]
    public async Task CatalogUnsavedChangesTracksEditsAndSaves()
    {
        using var workspace = new TestWorkspace();
        using var manager = new DatabaseManager();
        using var connection = manager.Connect("default", workspace.Root);
        var repositories = new RepositoryManager(manager);
        var entries = (CatalogDocumentRepository)repositories.For<CatalogDocument>();
        entries.Save("entry", new CatalogDocument
        {
            Id = "entry",
            Name = "Entry",
            Type = CatalogDocumentType.Media
        });
        using var viewModel = MainWindowViewModel.CreateForRepository(entries);
        var state = new OpenCatalogState();
        using var host = new CatalogServiceHost(state, () => viewModel, (_, exception) => throw exception);
        viewModel.AttachOpenCatalogState(state, host);
        using var catalog = host.ForPlugin("catalog-unsaved-changes-test").Active;

        Assert.False(catalog.HasUnsavedChanges);
        catalog.Properties["plugin.flag"] = "set";
        await catalog.SaveAsync();
        Assert.True(catalog.HasUnsavedChanges);
        Assert.True(viewModel.IsDirtyDocument);

        viewModel.CompleteSaveCatalog("/catalogs/media.scd");
        Assert.False(catalog.HasUnsavedChanges);
        Assert.False(viewModel.IsDirtyDocument);

        var item = Assert.Single(catalog.Items.Where(record => record.Id == "entry").ToList());
        item.Properties["plugin.note"] = "edited";
        await item.SaveAsync();
        Assert.True(catalog.HasUnsavedChanges);
        Assert.True(viewModel.IsDirtyDocument);

        viewModel.CompleteSaveCatalog("/catalogs/media.scd");
        Assert.False(catalog.HasUnsavedChanges);
        Assert.False(viewModel.IsDirtyDocument);
    }

    private static Dictionary<string, object?> RawLoan(string borrower, string since, string secret) =>
        new(StringComparer.Ordinal)
        {
            ["borrower"] = borrower,
            ["since"] = since,
            ["secret"] = secret,
            ["legacyExtra"] = "keep"
        };

    private sealed class SavingFeaturePlugin : IMenuPluginCapability
    {
        private const string CommandId = "test.save";

        public CatalogItem? ExecutedEntry { get; private set; }
        public CatalogItem? SavedEntry { get; private set; }


        public IReadOnlyCollection<IPositionedMenuItem> MenuContributions => [];

        public IReadOnlyCollection<IPositionedMenuItem> ContextMenuContributions =>
        [
            new TestMenuItem(CommandId, "Save", Order: 10) { Execute = (_, selection, token) => ExecuteAsync(selection, token) }
        ];

        private async Task ExecuteAsync(IReadOnlyCollection<CatalogItem> selection,
            CancellationToken cancellationToken = default)
        {
            var entry = Assert.Single(selection);
            ExecutedEntry = entry;
            entry.Properties[NoteKey] = "from-feature";
            await entry.SaveAsync(cancellationToken);
            SavedEntry = entry;
        }

    }
}
