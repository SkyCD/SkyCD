using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading.Tasks;
using Couchbase.Lite;
using DryIoc;
using SkyCD.Couchbase;
using SkyCD.Couchbase.DependencyInjection;
using SkyCD.Documents;
using SkyCD.Documents.Enum;
using SkyCD.Documents.Repository;
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.Plugin.Runtime.Security;
using SkyCD.Presentation.Catalog;
using SkyCD.Presentation.Exceptions;
using SkyCD.Presentation.Sources;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Capabilities.Sources;
using SkyCD.TestFixtures;
using SkyCD.TestSupport;
using Xunit;

namespace SkyCD.App.Tests;

public sealed class SourceRecordImportIntegrationTests : IDisposable
{
    private readonly AppDataSandbox sandbox = new();

    public void Dispose() => sandbox.Dispose();

    [Fact]
    public async Task MetadataOnly_RetriesPreserveCorrectionsAndReuseNestedFolders()
    {
        using var context = new TestContext();
        using var viewModel = context.CreateViewModel();
        SkyCD.SDK.Services.ISourceRecordImporter host = new SourceFactoryHostApi(() => viewModel);
        Assert.Equal(viewModel.CurrentCatalogPath, host.CatalogPath);
        var request = context.Request(Record("one"), Record("two"));
        await host.ImportAsync(request);
        var files = context.Catalog.GetAll().Where(entry => entry.Type == CatalogDocumentType.File).ToArray();
        Assert.Equal(2, files.Length);
        Assert.Equal(files[0].ParentId, files[1].ParentId);
        var nested = context.Catalog.Get(files[0].ParentId!);
        Assert.Equal("Albums", nested!.Name);
        Assert.Equal("Purchases", context.Catalog.Get(nested.ParentId!)!.Name);
        files[0] = files[0].WithName("Manually corrected");
        files[0].Properties["Title"] = "Manual title";
        context.Catalog.Save(files[0].Id, files[0]);
        await host.ImportAsync(request);
        Assert.Equal(5, context.Catalog.GetAll().Count);
        Assert.Equal("Manually corrected", context.Catalog.Get(files[0].Id)!.Name);
        Assert.Equal("Manual title", context.Catalog.Get(files[0].Id)!.Properties["Title"]);
        Assert.Empty(context.Queue.GetPending());
    }

    [Fact]
    public async Task ExistingFoldersAreReusedAndRecordIdentityIsScopedBySource()
    {
        using var context = new TestContext();
        using var viewModel = context.CreateViewModel();
        context.Catalog.Save("existing", new CatalogDocument
        {
            Id = "existing",
            ParentId = "library",
            Name = "Purchases",
            Type = CatalogDocumentType.Folder
        });
        var request = context.Request(Record("same-record"));
        await viewModel.ImportSourceRecordsAsync(request);
        await viewModel.ImportSourceRecordsAsync(request with { SourceId = "another-source" });
        Assert.Equal("existing", Assert.Single(context.Catalog.GetChildrenOf("library")).Id);
        var albums = Assert.Single(context.Catalog.GetChildrenOf("existing"));
        Assert.Equal(2, context.Catalog.GetChildrenOf(albums.Id).Count);
    }

    [Theory]
    [InlineData("..")]
    [InlineData(".")]
    [InlineData("/absolute")]
    [InlineData("C:\\absolute")]
    [InlineData("nested/name")]
    [InlineData("nested\\name")]
    [InlineData("NUL.txt")]
    [InlineData("COM1")]
    [InlineData("LPT².txt")]
    [InlineData("trailing.")]
    [InlineData("trailing ")]
    public async Task InvalidSegment_RejectsEntireBatch(string invalid)
    {
        using var context = new TestContext();
        using var viewModel = context.CreateViewModel();
        await Assert.ThrowsAsync<SourceRecordImportException>(() => viewModel.ImportSourceRecordsAsync(
            context.Request(Record("valid"), Record("invalid") with { FolderSegments = [invalid] })));
        Assert.Single(context.Catalog.GetAll());
        await Assert.ThrowsAsync<SourceRecordImportException>(() => viewModel.ImportSourceRecordsAsync(
            context.Request(Record("invalid") with { Name = invalid })));
        Assert.Single(context.Catalog.GetAll());
    }

    [Fact]
    public async Task PhysicalFile_IsValidatedAndItsSizeReachesAncestors()
    {
        using var context = new TestContext();
        using var viewModel = context.CreateViewModel();
        var path = Path.Combine(context.MediaDirectory, "download.bin");
        File.WriteAllBytes(path, new byte[17]);
        await viewModel.ImportSourceRecordsAsync(context.Request(Record("one") with { FilePath = path }));
        var file = Assert.Single(context.Catalog.GetAll(), entry => entry.Type == CatalogDocumentType.File);
        Assert.Equal(path, file.Properties["FullName"]);
        Assert.Equal(17, file.Size);
        Assert.Equal(17, context.Catalog.Get(file.ParentId!)!.Size);
        Assert.Equal(17, context.Catalog.Get("library")!.Size);
    }

    [Fact]
    public async Task OutsideOrMissingPhysicalFile_IsRejected()
    {
        using var context = new TestContext();
        using var outside = new TestWorkspace();
        using var viewModel = context.CreateViewModel();
        var outsidePath = Path.Combine(outside.Root, "outside.bin");
        File.WriteAllText(outsidePath, "outside");
        foreach (var path in new[] { outsidePath, Path.Combine(context.MediaDirectory, "missing.bin"), "relative.bin" })
        {
            await Assert.ThrowsAsync<SourceRecordImportException>(() => viewModel.ImportSourceRecordsAsync(
                context.Request(Record("one") with { FilePath = path })));
        }
        Assert.Single(context.Catalog.GetAll());
    }

    [Fact]
    public async Task SymlinkInAnyParent_IsRejectedEvenWhenItPointsInsideDestination()
    {
        if (OperatingSystem.IsWindows()) return;
        using var context = new TestContext();
        using var viewModel = context.CreateViewModel();
        var real = Directory.CreateDirectory(Path.Combine(context.MediaDirectory, "real")).FullName;
        File.WriteAllText(Path.Combine(real, "download.bin"), "payload");
        var link = Path.Combine(context.MediaDirectory, "link");
        Directory.CreateSymbolicLink(link, real);
        await Assert.ThrowsAsync<SourceRecordImportException>(() => viewModel.ImportSourceRecordsAsync(
            context.Request(Record("one") with { FilePath = Path.Combine(link, "download.bin") })));
        await Assert.ThrowsAsync<SourceRecordImportException>(() => viewModel.ImportSourceRecordsAsync(
            context.Request(Record("one")) with { DestinationFolder = link }));
        Assert.Single(context.Catalog.GetAll());
    }

    [Fact]
    public async Task CatalogSwitchWhileWaitingForGate_CannotWrite()
    {
        using var context = new TestContext();
        using var viewModel = context.CreateViewModel();
        Task? import = null;
        DatabaseGate.Run(context.Catalog.Collection.Database, () =>
        {
            import = viewModel.ImportSourceRecordsAsync(context.Request(Record("one")));
            viewModel.CurrentCatalogPath = Path.Combine(context.MediaDirectory, "other.scd");
        });
        await Assert.ThrowsAsync<SourceRecordImportException>(() => import!);
        Assert.Single(context.Catalog.GetAll());
        Assert.Empty(context.Queue.GetPending());
    }

    [Fact]
    public async Task WrongCatalogLoadingAndNonWritableCatalogs_AreRejected()
    {
        using var context = new TestContext();
        using var viewModel = context.CreateViewModel();
        await Assert.ThrowsAsync<SourceRecordImportException>(() => viewModel.ImportSourceRecordsAsync(
            context.Request(Record("one")) with { CatalogPath = "another.scd" }));
        viewModel.SetFileFormatAvailability(true, false, false);
        await Assert.ThrowsAsync<SourceRecordImportException>(() => viewModel.ImportSourceRecordsAsync(context.Request(Record("one"))));
        viewModel.SetFileFormatAvailability(true, true, true);
        viewModel.BeginCatalogLoad();
        await Assert.ThrowsAsync<SourceRecordImportException>(() => viewModel.ImportSourceRecordsAsync(context.Request(Record("one"))));
        Assert.Single(context.Catalog.GetAll());
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("file")]
    public async Task InvalidSelectedParent_DoesNotFallBackToRoot(string parent)
    {
        using var context = new TestContext();
        using var viewModel = context.CreateViewModel();
        context.Catalog.Save("file", new CatalogDocument { Id = "file", Name = "file", ParentId = "library", Type = CatalogDocumentType.File });
        await Assert.ThrowsAsync<SourceRecordImportException>(() => viewModel.ImportSourceRecordsAsync(
            context.Request(Record("one")) with { CatalogParentId = parent }));
        Assert.Equal(2, context.Catalog.GetAll().Count);
    }

    [Fact]
    public async Task MetadataCannotSmugglePathsSecretsOrSourceIdentity()
    {
        using var context = new TestContext();
        using var viewModel = context.CreateViewModel();
        var record = Record("one") with
        {
            Properties = new Dictionary<string, string>
            {
                ["FullName"] = "/etc/passwd",
                ["Path"] = "/etc",
                ["AccessToken"] = "secret",
                ["skycd.source_id"] = "forged",
                ["Title"] = "Purchased album"
            }
        };
        await viewModel.ImportSourceRecordsAsync(context.Request(record));
        var file = Assert.Single(context.Catalog.GetAll(), entry => entry.Type == CatalogDocumentType.File);
        Assert.False(file.Properties.ContainsKey("FullName"));
        Assert.False(file.Properties.ContainsKey("Path"));
        Assert.False(file.Properties.ContainsKey("AccessToken"));
        Assert.Equal("purchase-source", file.Properties["skycd.source_id"]);
        Assert.Equal("Purchased album", file.Properties["Title"]);
    }

    [Fact]
    public async Task SourceFolderState_IsProtectedAndPortableAndRemovalKeepsImports()
    {
        using var context = new TestContext();
        using var viewModel = context.CreateViewModel();
        var manager = new SkyCD.Plugin.Runtime.Managers.FileFormatManager([],
            secretPropertyProviders: [new SecretFields()], protectionPassword: () => "portable password");
        context.Catalog.PrepareForStorage = manager.ProtectForStorage;
        var previousPassword = SkyCD.Plugin.Runtime.Security.CatalogPropertyProtection.CatalogPassword;
        try
        {
            SkyCD.Plugin.Runtime.Security.CatalogPropertyProtection.CatalogPassword = "portable password";
            var host = new SourceFactoryHostApi(() => viewModel);
            var state = new SourceFolderState("purchase-source", "library", "Purchase Inbox",
                new Dictionary<string, string> { [SecretFields.Key] = "imap credential" });
            await host.SaveFolderAsync(context.CatalogPath, state);
            var stored = Assert.Single(context.Catalog.GetChildrenOf("library"));
            Assert.NotEqual("imap credential", stored.Properties[SecretFields.Key]);
            Assert.True(SkyCD.Plugin.Runtime.Security.CatalogPropertyProtection.IsEncrypted(stored.Properties[SecretFields.Key]));
            await host.ImportAsync(context.Request(Record("one")));
            Assert.Single(context.Catalog.GetChildrenOf(stored.Id));

            viewModel.CurrentCatalogPath = Path.Combine(context.MediaDirectory, "moved.ascd");
            var freshHost = new SourceFactoryHostApi(() => viewModel);
            var restored = Assert.Single(await freshHost.ReadFoldersAsync(viewModel.CurrentCatalogPath));
            Assert.Equal("imap credential", restored.Properties[SecretFields.Key]);
            SkyCD.Plugin.Runtime.Security.CatalogPropertyProtection.CatalogPassword = "wrong password";
            await Assert.ThrowsAsync<SourceRecordImportException>(() => freshHost.ReadFoldersAsync(viewModel.CurrentCatalogPath));
            SkyCD.Plugin.Runtime.Security.CatalogPropertyProtection.CatalogPassword = "portable password";
            await freshHost.SaveFolderAsync(viewModel.CurrentCatalogPath, restored with { Properties = new Dictionary<string, string>() });
            Assert.Empty(Assert.Single(await freshHost.ReadFoldersAsync(viewModel.CurrentCatalogPath)).Properties);
            Assert.Single(context.Catalog.GetAll(), entry => entry.Type == CatalogDocumentType.File);
        }
        finally
        {
            SkyCD.Plugin.Runtime.Security.CatalogPropertyProtection.CatalogPassword = previousPassword;
        }
    }

    [Fact]
    public async Task SourceFolderState_AscdRoundTripToIndependentDatabaseNeedsOnlyCatalogPassword()
    {
        const string password = "portable catalog password";
        const string credential = "unique-imap-credential-for-portability";
        using var transfer = new TestWorkspace();
        var path = transfer.GetPath("portable.ascd");
        var previousPassword = CatalogPropertyProtection.CatalogPassword;
        var previousDefaultPassword = CatalogPropertyProtection.DefaultPassword;
        var previousNextSavePassword = CatalogPropertyProtection.NextSavePassword;
        try
        {
            CatalogPropertyProtection.CatalogPassword = password;
            CatalogPropertyProtection.DefaultPassword = null;
            CatalogPropertyProtection.NextSavePassword = null;
            string sourceAppData;
            string sourceFolderId;
            string encryptedState;
            using (var sourceSandbox = new AppDataSandbox())
            using (var source = new TestContext())
            using (var sourceViewModel = source.CreateViewModel())
            {
                sourceAppData = sourceSandbox.Root;
                var formats = new FileFormatManager([LegacyAscdReaderFixture.CreateReader()],
                    secretPropertyProviders: [new SecretFields()], protectionPassword: () => password);
                source.Catalog.PrepareForStorage = formats.ProtectForStorage;
                var sourceHost = new SourceFactoryHostApi(() => sourceViewModel);
                await sourceHost.SaveFolderAsync(source.CatalogPath,
                    new SourceFolderState("purchase-source", "library", "Purchase Inbox",
                        new Dictionary<string, string> { [SecretFields.Key] = credential }));
                var folder = Assert.Single(source.Catalog.GetChildrenOf("library"));
                sourceFolderId = folder.Id;
                encryptedState = Assert.IsType<string>(folder.Properties[SecretFields.Key]);
                Assert.True(CatalogPropertyProtection.IsEncrypted(encryptedState));
                Assert.True(await new CatalogSaveService(formats).SaveAsync(path, source.Catalog.GetAll(), [],
                    _ => throw new InvalidOperationException("Source folder properties must be representable."),
                    selectedFormatId: "legacy-ascd"));
            }

            // The source database and all of its machine-local application data are gone.
            Assert.False(Directory.Exists(sourceAppData));
            using (var stream = File.OpenRead(path))
            using (var deflate = new DeflateStream(stream, CompressionMode.Decompress))
            using (var reader = new StreamReader(deflate))
            {
                var payload = await reader.ReadToEndAsync();
                Assert.Contains(SecretFields.Key, payload);
                Assert.DoesNotContain(credential, payload);
                Assert.DoesNotContain(password, payload);
            }

            CatalogPropertyProtection.CatalogPassword = null;
            using var destinationSandbox = new AppDataSandbox();
            Assert.Empty(Directory.GetFileSystemEntries(destinationSandbox.Root));
            using var destinationDatabase = new DatabaseManager();
            using var destinationConnection = destinationDatabase.Connect("default",
                Path.Combine(destinationSandbox.Root, "fresh-profile"));
            var destinationRepositories = new RepositoryManager(destinationDatabase);
            var destination = Assert.IsType<CatalogDocumentRepository>(destinationRepositories.For<CatalogDocument>());
            Assert.Empty(destination.GetAll());
            var freshFormats = new FileFormatManager([LegacyAscdReaderFixture.CreateReader()],
                secretPropertyProviders: [new SecretFields()], protectionPassword: () => null);
            var entries = await new CatalogLoadService(freshFormats).LoadAsync(path,
                (payload, _) => CatalogImportTests.Extract(payload!), new Progress<int>(_ => { }));
            foreach (var entry in entries)
            {
                destination.Save(entry.Id, entry);
            }

            var reloadedFolder = Assert.Single(destination.GetChildrenOf("library"));
            Assert.Equal(sourceFolderId, reloadedFolder.Id);
            Assert.Equal(encryptedState, reloadedFolder.Properties[SecretFields.Key]);
            Assert.True(CatalogPropertyProtection.IsEncrypted(reloadedFolder.Properties[SecretFields.Key]));
            using var destinationViewModel = new MainWindowViewModel(destinationRepositories) { CurrentCatalogPath = path };
            var destinationHost = new SourceFactoryHostApi(() => destinationViewModel);
            CatalogPropertyProtection.CatalogPassword = "wrong password";
            await Assert.ThrowsAsync<SourceRecordImportException>(() => destinationHost.ReadFoldersAsync(path));
            CatalogPropertyProtection.CatalogPassword = password;
            var restored = Assert.Single(await destinationHost.ReadFoldersAsync(path));
            Assert.Equal(credential, restored.Properties[SecretFields.Key]);
        }
        finally
        {
            CatalogPropertyProtection.CatalogPassword = previousPassword;
            CatalogPropertyProtection.DefaultPassword = previousDefaultPassword;
            CatalogPropertyProtection.NextSavePassword = previousNextSavePassword;
        }
    }

    [Fact]
    public async Task SourceFolderState_RejectsStaleCatalogAndIdentityOverrides()
    {
        using var context = new TestContext();
        using var viewModel = context.CreateViewModel();
        var state = new SourceFolderState("purchase-source", "library", "Purchase Inbox", new Dictionary<string, string>());
        await Assert.ThrowsAsync<SourceRecordImportException>(() => viewModel.SaveSourceFolderAsync("stale.ascd", state));
        await Assert.ThrowsAsync<SourceRecordImportException>(() => viewModel.ReadSourceFoldersAsync("stale.ascd"));
        await Assert.ThrowsAsync<SourceRecordImportException>(() => viewModel.SaveSourceFolderAsync(context.CatalogPath,
            state with { Properties = new Dictionary<string, string> { ["skycd.source_id"] = "forged" } }));
        Assert.Single(context.Catalog.GetAll());
    }

    private sealed class SecretFields : SkyCD.SDK.Capabilities.IHasSecretProperties
    {
        internal const string Key = "skycd.purchase_inbox_state";
        public string[] SecretPropertiesNames => [Key];
    }

    private static SourceRecord Record(string id) => new(id, ["Purchases", "Albums"], id + ".album", null,
        new Dictionary<string, string>());

    private sealed class TestContext : IDisposable
    {
        private readonly Container container = new();
        private readonly TestWorkspace workspace = new();

        public TestContext()
        {
            new CouchbaseServiceRegistrator().RegisterServices(container);
            Repositories = container.Resolve<RepositoryManager>();
            Catalog = (CatalogDocumentRepository)Repositories.For<CatalogDocument>();
            Queue = (CaptureMetadataQueueRepository)Repositories.For<CaptureMetadataQueueDocument>();
            Catalog.Save("library", new CatalogDocument { Id = "library", Name = "Library", Type = CatalogDocumentType.Folder });
        }

        public RepositoryManager Repositories { get; }
        public CatalogDocumentRepository Catalog { get; }
        public CaptureMetadataQueueRepository Queue { get; }
        public string MediaDirectory => workspace.Root;
        public string CatalogPath => Path.Combine(MediaDirectory, "purchases.scd");
        public MainWindowViewModel CreateViewModel() => new(Repositories) { CurrentCatalogPath = CatalogPath };
        public SourceRecordImport Request(params SourceRecord[] records) => new(CatalogPath, "purchase-source", null, MediaDirectory, records);

        public void Dispose()
        {
            try { container.Resolve<DatabaseManager>().GetDatabase().Close(); }
            catch (Exception exception) when (exception is CouchbaseException or InvalidOperationException) { }
            container.Dispose();
            workspace.Dispose();
        }
    }
}
