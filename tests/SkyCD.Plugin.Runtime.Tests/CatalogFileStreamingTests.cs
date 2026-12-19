using SkyCD.SDK.Services;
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
using SkyCD.SDK.Capabilities;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.SDK.Capabilities.FileFormats;
using SkyCD.SDK.Plugins;
using SkyCD.TestSupport;
using Xunit;

namespace SkyCD.Plugin.Runtime.Tests;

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
    public async Task ReadReportsAProviderFailureAfterAnItemWasYielded()
    {
        var readStarted = false;
        var disposed = false;
        var error = new InvalidDataException("Malformed item.");
        var reader = new TypedFormat(read: (_, _) => ReadAsync());
        var manager = new FileFormatManager([reader],
            resolvePluginId: capability => ReferenceEquals(capability, reader) ? "marketplace-reader" : null);
        var read = manager.ReadCatalog("file.catalog", "typed").Records;
        Assert.False(readStarted);
        var failures = new ConcurrentBag<PluginFailure>();
        void Reported(PluginFailure failure) => failures.Add(failure);
        PluginFailure.Reported += Reported;
        try
        {
            await using var cursor = read.GetAsyncEnumerator();
            Assert.True(await cursor.MoveNextAsync());
            Assert.True(readStarted);
            Assert.Equal("one", cursor.Current.Id);
            var failure = await Assert.ThrowsAsync<FileFormatReadFailedException>(() => cursor.MoveNextAsync().AsTask());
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

        async IAsyncEnumerable<CatalogRecord> ReadAsync()
        {
            readStarted = true;
            try
            {
                yield return new CatalogRecord("one", "One", CatalogRecordKind.File);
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
    public async Task ReadCombinesTheConsumerCancellationTokenAndDisposesTheProvider()
    {
        var disposed = false;
        using var requestCancellation = new CancellationTokenSource();
        using var consumerCancellation = new CancellationTokenSource();
        var manager = new FileFormatManager([new TypedFormat(read: (_, token) => ReadAsync(token))]);
        var read = manager.ReadCatalog("file.catalog", "typed", requestCancellation.Token).Records;
        await using var cursor = read.GetAsyncEnumerator(consumerCancellation.Token);
        Assert.True(await cursor.MoveNextAsync());
        consumerCancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cursor.MoveNextAsync().AsTask());
        Assert.True(disposed);

        async IAsyncEnumerable<CatalogRecord> ReadAsync([EnumeratorCancellation] CancellationToken token)
        {
            try
            {
                await Task.Yield();
                Assert.True(token.CanBeCanceled);
                yield return NewRecord("one");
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
        var written = new List<CatalogRecord>();
        var properties = new SkyCD.SDK.Properties.PropertiesCollection { ["tags"] = new[] { "marked" } };
        var records = new[]
        {
            NewRecord("one"),
            NewRecord("two")
        };
        var writer = new TypedFormat(write: async (_, catalog, token) =>
        {
            Assert.Same(properties["tags"], catalog.Properties["tags"]);
            await foreach (var record in catalog.Items.ReadDocumentsAsync(token).WithCancellation(token))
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
            new CatalogRecordCollection(records, properties));
        Assert.Equal(2, written.Count);
        Assert.All(records, record => Assert.Equal(Secret, record.Properties[SecretName]));

        var read = manager.ReadCatalog("file.catalog", "typed").Records;
        var ids = new List<string>();
        await foreach (var record in read)
        {
            Assert.Equal(Secret, record.Properties[SecretName]);
            ids.Add(record.Id);
            var encrypted = written[ids.Count - 1].Properties[SecretName];
            Assert.Same(encrypted, encryption.Parse(SecretName, encrypted));
        }

        Assert.Equal(["one", "two"], ids);

        async IAsyncEnumerable<CatalogRecord> ReadAsync([EnumeratorCancellation] CancellationToken token)
        {
            foreach (var record in written)
            {
                await Task.Yield();
                token.ThrowIfCancellationRequested();
                yield return record with
                {
                    Properties = new SkyCD.SDK.Properties.PropertiesCollection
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
            await foreach (var record in catalog.Items.ReadDocumentsAsync(token).WithCancellation(token))
            {
                await target.WriteAsync(Encoding.UTF8.GetBytes(record.Id), token);
            }
        })], resolvePluginId: _ => "marketplace-writer");

        var failure = await Assert.ThrowsAsync<InvalidDataException>(() => manager.WriteCatalogFileAsync("typed", path,
            new FailingRepository(FailingRecords())));
        Assert.Equal("marketplace-writer", FileFormatManager.GetFailurePluginId(failure));

        Assert.Equal("existing data", await File.ReadAllTextAsync(path));
        Assert.Empty(Directory.GetDirectories(workspace.Root, ".skycd-save-*"));

        static async IAsyncEnumerable<CatalogRecord> FailingRecords()
        {
            yield return NewRecord("one");
            await Task.Yield();
            throw new InvalidDataException("Malformed record.");
        }
    }

    private static CatalogRecord NewRecord(string id) =>
        new(id, id, CatalogRecordKind.File)
        {
            Properties = new SkyCD.SDK.Properties.PropertiesCollection { [SecretName] = Secret, ["public"] = id }
        };

    private sealed class FailingRepository(IAsyncEnumerable<CatalogRecord> records) : ICatalog, ICatalogItems
    {
        public string Id => string.Empty;
        public SkyCD.SDK.Properties.PropertiesCollection Properties { get; } = new();
        public ICatalogItems Items => this;
        public Type ElementType => throw SourceFailed();
        public Expression Expression => throw SourceFailed();
        public IQueryProvider Provider => throw SourceFailed();
        public IEnumerator<CatalogRecord> GetEnumerator() => throw SourceFailed();
        IEnumerator IEnumerable.GetEnumerator() => throw SourceFailed();
        public IAsyncEnumerable<CatalogRecord> ReadDocumentsAsync(CancellationToken cancellationToken = default) => records;
        private static InvalidDataException SourceFailed() => new("The source failed.");
        public Task SavePropertiesAsync(SkyCD.SDK.Properties.PropertiesCollection properties,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task ReplaceDocumentsAsync(IAsyncEnumerable<CatalogRecord> documents,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task UpsertAsync(ICatalogMediaToken token, CatalogRecord record,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task DeleteAsync(ICatalogMediaToken token, string sourceRecordId,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public void Dispose() { }
    }

    private sealed class PropertyProvider : IHasSecretProperties
    {
        public string[] SecretPropertiesNames => [SecretName];
    }

    private sealed class ReadOnlyFormat(FileFormatDescriptor descriptor) : IFileReader
    {
        public FileFormatDescriptor SupportedFormat { get; } = descriptor;

        public FileReadResult
            ReadAsync(string sourcePath, CancellationToken cancellationToken) =>
            new(AsyncEnumerable.Empty<CatalogRecord>(), new Dictionary<string, object?>());
    }

    private sealed class TypedFormat(
        Func<string, CancellationToken, IAsyncEnumerable<CatalogRecord>>? read = null,
        Func<string, ICatalog, CancellationToken, Task>? write = null)
        : IFileReader, IFileWriter
    {
        public FileFormatDescriptor SupportedFormat { get; } = new("typed", "Typed", [".catalog"], [], true, true);

        public FileReadResult
            ReadAsync(string sourcePath, CancellationToken cancellationToken) =>
            new(read?.Invoke(sourcePath, cancellationToken) ?? throw new InvalidOperationException("The reader was unexpected."),
                new Dictionary<string, object?>());

        public async Task<long> WriteAsync(string destinationPath, ICatalog catalog, CancellationToken cancellationToken)
        {
            await (write?.Invoke(destinationPath, catalog, cancellationToken) ?? throw new InvalidOperationException("The writer was unexpected."));
            return File.Exists(destinationPath) ? new FileInfo(destinationPath).Length : 0;
        }
    }
}
