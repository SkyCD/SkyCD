
using SkyCD.Core.Plugins.Runtime.FileFormats;
using SkyCD.Core.Plugins.Runtime.FileFormats.Exceptions;
using SkyCD.SDK.Database.Catalog.Items;
using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Linq.Expressions;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Plugin.Runtime.Exceptions;
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.Plugin.Runtime.Security;
using SkyCD.SDK.Database.Catalog.Properties.Security;

using SkyCD.SDK.FileFormats;
using SkyCD.SDK.FileFormats.Reading;
using SkyCD.SDK.FileFormats.Writing;
using SkyCD.SDK.Plugins;
using SkyCD.TestSupport;
using Xunit;
using SkyCD.SDK.Database.Catalog;

namespace SkyCD.Core.Tests;

public sealed class CatalogFileStreamingTests
{
    private const string SecretName = "example.session";
    private const string Secret = "sample-session-value";
    private const string Password = "test password";

    [Fact]
    public void RoutingSelectsOnlyTheRequestedCapability()
    {
        var reader = new ReadOnlyFormat(new FileFormatDescriptor("reader", "Reader", [".readonly"], [], true, false));
        var manager = new FileFormatManager([reader, new TypedFormat()]);

        Assert.Same(reader, manager.GetReaderFor("file.readonly"));
        Assert.Throws<FileFormatReadOnlyException>(() => manager.GetWriterForFormat("reader"));
        Assert.Equal("typed", manager.GetWriterForFormat("typed").SupportedFormat.FormatId);
    }

    [Fact]
    public async Task ReadPreservesDuplicateIdsForCatalogImportValidation()
    {
        CatalogItem[] records =
        [
            new("duplicate", "First", CatalogItemKind.File),
            new("other", "Other", CatalogItemKind.File),
            new("duplicate", "Second", CatalogItemKind.File)
        ];
        var manager = new FileFormatManager([new TypedFormat(read: (_, _) => records.ToAsyncEnumerable())]);

        using var catalog = await manager.ReadCatalog("file.catalog", "typed");

        Assert.Equal(records, catalog.Items.ToArray());
    }

    [Fact]
    public async Task ReplaceReportsChangesEvenWhenRecordsShareIds()
    {
        var item = new CatalogItem("duplicate", "First", CatalogItemKind.File);
        var other = new CatalogItem("removed", "Removed", CatalogItemKind.File);
        var duplicate = item with { Name = "Second" };
        var unchanged = new CatalogItem("unchanged", "Unchanged", CatalogItemKind.File);
        using var catalog = new CatalogItemCollection([item, other, unchanged]);
        var changes = new List<CatalogItem>();
        catalog.Changed += (_, changed) => changes.Add(changed);

        await catalog.ReplaceAsync(new[] { item, unchanged, duplicate }.ToAsyncEnumerable());

        Assert.Equal(new[] { item, unchanged, duplicate }, catalog.ToArray());
        Assert.Equal(new[] { item, duplicate, other }, changes);

        changes.Clear();
        await catalog.ReplaceAsync(new[] { item, unchanged, duplicate }.ToAsyncEnumerable());
        Assert.Empty(changes);

        await catalog.ReplaceAsync(new[] { item, unchanged }.ToAsyncEnumerable());
        Assert.Equal(new[] { item }, changes);
        Assert.Equal(new[] { item, unchanged }, catalog.ToArray());
    }

    [Fact]
    public async Task ReadReportsAProviderFailureAfterAnItemWasYielded()
    {
        var readStarted = false;
        var disposed = false;
        var error = new InvalidDataException("Malformed item.");
        var reader = new TypedFormat(read: (_, _) => ReadAsync());
        var manager = new FileFormatManager([reader],
            resolvePluginId: capability => ReferenceEquals(capability, reader) ? "marketplace-reader" : null);
        var failures = new ConcurrentBag<PluginFailure>();
        void Reported(PluginFailure failure) => failures.Add(failure);
        PluginFailure.Reported += Reported;
        try
        {
            var failure = await Assert.ThrowsAsync<FileFormatReadFailedException>(() =>
                manager.ReadCatalog("file.catalog", "typed"));
            Assert.True(readStarted);
            Assert.Same(error, failure.InnerException);
            Assert.Equal("marketplace-reader", FileFormatManager.GetFailurePluginId(failure));
            Assert.Equal("Malformed item.", failure.Message);
            Assert.True(disposed);
            Assert.Contains(failures, failure => failure.Operation == "read");
        }
        finally
        {
            PluginFailure.Reported -= Reported;
        }

        async IAsyncEnumerable<CatalogItem> ReadAsync()
        {
            readStarted = true;
            try
            {
                yield return new CatalogItem("one", "One", CatalogItemKind.File);
                await Task.Yield();
                throw error;
            }
            finally
            {
                disposed = true;
            }
        }
    }

    [Fact]
    public async Task ReadPropagatesCancellationAndDisposesTheProvider()
    {
        var disposed = false;
        using var requestCancellation = new CancellationTokenSource();
        var manager = new FileFormatManager([new TypedFormat(read: (_, token) => ReadAsync(token))]);
        var read = manager.ReadCatalog("file.catalog", "typed", requestCancellation.Token);
        var exception = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => read);
        Assert.Equal(requestCancellation.Token, exception.CancellationToken);
        Assert.True(disposed);

        async IAsyncEnumerable<CatalogItem> ReadAsync([EnumeratorCancellation] CancellationToken token)
        {
            try
            {
                await Task.Yield();
                Assert.True(token.CanBeCanceled);
                yield return NewRecord("one");
                requestCancellation.Cancel();
                token.ThrowIfCancellationRequested();
            }
            finally
            {
                disposed = true;
            }
        }
    }

    [Fact]
    public async Task WritersReceiveProtectedPropertiesAndReadProtectionLastsAcrossItems()
    {
        var encryption = EncryptedPropertyService.Instance;
        var written = new List<CatalogItem>();
        var properties = new SkyCD.SDK.Database.Catalog.Properties.PropertiesCollection { ["tags"] = new[] { "marked" } };
        var records = new[]
        {
            NewRecord("one"),
            NewRecord("two")
        };
        var writer = new TypedFormat(write: async (_, catalog, token) =>
        {
            Assert.Same(properties["tags"], catalog.Properties["tags"]);
            await foreach (var record in catalog.Items.GetAll(token).WithCancellation(token))
            {
                Assert.True(encryption.IsPropertyEncrypted(record.Properties[SecretName]));
                Assert.Equal(record.Id, record.Properties["public"]);
                written.Add(record);
            }
        }, read: (_, token) => ReadAsync(token));
        var manager = new FileFormatManager([writer], secretPropertyProviders: [new PropertyProvider()],
            protectionPassword: () => Password);

        using var workspace = new TestWorkspace();
        await manager.WriteCatalogAsync("typed", workspace.GetPath("catalog.catalog"),
            new CatalogItemCollection(records, properties));
        Assert.Equal(2, written.Count);
        Assert.All(records, record => Assert.Equal(Secret, record.Properties[SecretName]));

        using var read = await manager.ReadCatalog("file.catalog", "typed");
        var ids = new List<string>();
        await foreach (var record in read.Items.GetAll())
        {
            Assert.Equal(Secret, record.Properties[SecretName]);
            ids.Add(record.Id);
            var encrypted = written[ids.Count - 1].Properties[SecretName];
            Assert.Same(encrypted, encryption.Parse(SecretName, encrypted));
        }

        Assert.Equal(["one", "two"], ids);

        async IAsyncEnumerable<CatalogItem> ReadAsync([EnumeratorCancellation] CancellationToken token)
        {
            foreach (var record in written)
            {
                await Task.Yield();
                token.ThrowIfCancellationRequested();
                yield return record with
                {
                    Properties = new SkyCD.SDK.Database.Catalog.Properties.PropertiesCollection
                    {
                        [SecretName] = encryption.Parse(SecretName, record.Properties[SecretName])
                    }
                };
            }
        }
    }

    [Fact]
    public async Task WriteFileLeavesTheExistingCatalogUntouchedWhenTheRecordStreamFails()
    {
        using var workspace = new TestWorkspace();
        var path = workspace.CreateFile("catalog.catalog", "existing data");
        var manager = new FileFormatManager([new TypedFormat(write: async (destinationPath, catalog, token) =>
        {
            await using var target = new FileStream(destinationPath, FileMode.CreateNew);
            await foreach (var record in catalog.Items.GetAll(token).WithCancellation(token))
            {
                await target.WriteAsync(Encoding.UTF8.GetBytes(record.Id), token);
            }
        })], resolvePluginId: _ => "marketplace-writer");

        var failure = await Assert.ThrowsAsync<InvalidDataException>(() => manager.WriteCatalogFileAsync("typed", path,
            new FailingRepository(FailingRecords())));
        Assert.Equal("marketplace-writer", FileFormatManager.GetFailurePluginId(failure));

        Assert.Equal("existing data", await File.ReadAllTextAsync(path));
        Assert.Empty(Directory.GetDirectories(workspace.Root, ".skycd-save-*"));

        static async IAsyncEnumerable<CatalogItem> FailingRecords()
        {
            yield return NewRecord("one");
            await Task.Yield();
            throw new InvalidDataException("Malformed record.");
        }
    }

    private static CatalogItem NewRecord(string id) =>
        new(id, id, CatalogItemKind.File)
        {
            Properties = new SkyCD.SDK.Database.Catalog.Properties.PropertiesCollection { [SecretName] = Secret, ["public"] = id }
        };

    private sealed class FailingRepository(IAsyncEnumerable<CatalogItem> records) : ICatalog, ICatalogItemsCollection
    {
        public event EventHandler<CatalogItem>? Changed { add { } remove { } }

        public string Id => string.Empty;
        public SkyCD.SDK.Database.Catalog.Properties.PropertiesCollection Properties { get; } = new();
        public ICatalogItemsCollection Items => this;
        public Type ElementType => throw SourceFailed();
        public Expression Expression => throw SourceFailed();
        public IQueryProvider Provider => throw SourceFailed();
        public IEnumerator<CatalogItem> GetEnumerator() => throw SourceFailed();
        IEnumerator IEnumerable.GetEnumerator() => throw SourceFailed();
        public IAsyncEnumerable<CatalogItem> GetAll(CancellationToken cancellationToken = default) => records;
        private static InvalidDataException SourceFailed() => new("The source failed.");
        public Task SaveAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task ReplaceAsync(IAsyncEnumerable<CatalogItem> documents,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public void Dispose() { }
    }

    private sealed class PropertyProvider : IHasSecretProperties
    {
        public string[] SecretPropertiesNames => [SecretName];
    }

    private sealed class ReadOnlyFormat(FileFormatDescriptor descriptor) : IFileReaderCapability
    {
        public FileFormatDescriptor SupportedFormat { get; } = descriptor;

        public Task ReadAsync(string sourcePath, ICatalog catalog, CancellationToken cancellationToken) =>
            Task.CompletedTask;
    }

    private sealed class TypedFormat(
        Func<string, CancellationToken, IAsyncEnumerable<CatalogItem>>? read = null,
        Func<string, ICatalog, CancellationToken, Task>? write = null)
        : IFileReaderCapability, IFileWriterCapability
    {
        public FileFormatDescriptor SupportedFormat { get; } = new("typed", "Typed", [".catalog"], [], true, true);

        public async Task ReadAsync(string sourcePath, ICatalog catalog, CancellationToken cancellationToken) =>
            await catalog.Items.ReplaceAsync(
                read?.Invoke(sourcePath, cancellationToken) ?? throw new InvalidOperationException("The reader was unexpected."),
                cancellationToken).ConfigureAwait(false);

        public async Task<long> WriteAsync(string destinationPath, ICatalog catalog, CancellationToken cancellationToken)
        {
            await (write?.Invoke(destinationPath, catalog, cancellationToken) ?? throw new InvalidOperationException("The writer was unexpected."));
            return File.Exists(destinationPath) ? new FileInfo(destinationPath).Length : 0;
        }
    }
}
